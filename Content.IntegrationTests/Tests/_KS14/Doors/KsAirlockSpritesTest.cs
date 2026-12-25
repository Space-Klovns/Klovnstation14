using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.Client.Wires.Visualizers;
using Content.Client._KS14.Doors;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Doors;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Power.EntitySystems;
using Content.Shared.SprayPainter.Prototypes;
using Robust.Client.GameObjects;
using Robust.Client.ResourceManagement;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._KS14.Doors;

[TestOf(typeof(KsDoorEffectsComponent))]
public sealed class KsAirlockSpritesTest : GameTest
{
    /// <summary>
    ///     Where the fork's door sprites are, each with its overlays in an <c>Effects</c> folder.
    /// </summary>
    private static readonly string[] SpriteDirectories =
    [
        "/Textures/_KS14/Structures/Doors/Airlocks/",
        "/Textures/_KS14/Structures/Doors/Destiny/",
    ];

    private static readonly EntProtoId Airlock = "Airlock";
    private static readonly EntProtoId AirlockCargo = "AirlockCargo";
    private static readonly EntProtoId AirlockGlass = "AirlockGlass";
    private static readonly EntProtoId AirlockCargoGlass = "AirlockCargoGlass";
    private static readonly EntProtoId AirlockLabs = "AirlockLabs";
    private static readonly EntProtoId DestinyAirlock = "KsAirlockDestiny";
    private static readonly EntProtoId DestinyCommandAltAirlock = "KsAirlockDestinyCommandAlt";
    private static readonly EntProtoId Firelock = "Firelock";

    private static readonly ProtoId<PaintableGroupCategoryPrototype> AirlockCategory = "Airlocks";
    private static readonly ProtoId<PaintableGroupPrototype> UpstreamGroup = "AirlockStandard";
    private static readonly ProtoId<PaintableGroupPrototype> DestinyGroup = "KsAirlockDestiny";

    private static IEnumerable<TestCaseData> PaintingCases()
    {
        yield return new TestCaseData(AirlockGlass, AirlockCargoGlass, "/Textures/_KS14/Structures/Doors/Airlocks/Glass/cargo.rsi");
        yield return new TestCaseData(DestinyAirlock, DestinyCommandAltAirlock, "/Textures/_KS14/Structures/Doors/Destiny/Standard/command_alt.rsi");
        yield return new TestCaseData(AirlockLabs, Airlock, "/Textures/_KS14/Structures/Doors/Airlocks/Standard/basic.rsi");
        yield return new TestCaseData(AirlockLabs, AirlockCargo, "/Textures/_KS14/Structures/Doors/Airlocks/Standard/cargo.rsi");
    }

    private static IEnumerable<TestCaseData> IdleCases()
    {
        yield return new TestCaseData(AirlockLabs);
        yield return new TestCaseData(DestinyAirlock);
    }

    public override PoolSettings PoolSettings => new() { Connected = true };

    /// <summary>
    ///     A new airlock merged from upstream would use upstream's sprites, which the fork's copies replace.
    ///     Read from the YAML, as tests don't load the sprites of prototypes.
    /// </summary>
    [Test]
    public async Task NoPrototypeUsesUpstreamAirlockSprites()
    {
        var client = Pair.Client;
        var resourceManager = client.ResolveDependency<IResourceManager>();

        await client.WaitAssertion(() =>
        {
            var offenders = new List<string>();
            foreach (var path in resourceManager.ContentFindFiles("/Prototypes/"))
            {
                if (path.Extension != "yml")
                    continue;

                var lines = resourceManager.ContentFileReadAllText(path).Split('\n');
                for (var i = 0; i < lines.Length; i++)
                {
                    var line = lines[i].Split('#')[0];
                    if (line.Contains("Doors/Airlocks/") && !line.Contains("_KS14/"))
                        offenders.Add($"{path}:{i + 1}");
                }
            }

            Assert.That(offenders, Is.Empty, "These use upstream airlock sprites instead of the _KS14 copies");
        });
    }

    [Test]
    public async Task EveryDoorDrawsItsOwnEffects()
    {
        var client = Pair.Client;
        var prototypeManager = client.ResolveDependency<IPrototypeManager>();

        await client.WaitAssertion(() =>
        {
            var doors = prototypeManager.EnumeratePrototypes<EntityPrototype>()
                .Where(prototype => !prototype.Abstract &&
                                    prototype.TryGetComponent<KsDoorEffectsComponent>(out _, CEntMan.ComponentFactory))
                .ToList();
            Assert.That(doors, Is.Not.Empty);

            Assert.Multiple(() =>
            {
                foreach (var prototype in doors)
                {
                    var uid = CSpawn(prototype.ID);
                    AssertOwnEffects(prototypeManager, uid, prototype.ID);
                    AssertAnimationsFit(uid, prototype.ID);
                    CEntMan.DeleteEntity(uid);
                }
            });
        });
    }

    /// <summary>
    ///     An opening animation may run longer than the door takes to open, but must not fight the closing one.
    /// </summary>
    [Test]
    public async Task ClosingStopsALongerOpeningAnimation()
    {
        var server = Pair.Server;
        var client = Pair.Client;
        var testMap = await Pair.CreateTestMap();

        var uid = EntityUid.Invalid;
        await server.WaitPost(() => uid = SEntMan.SpawnEntity(Airlock, testMap.GridCoords));
        await Pair.RunTicksSync(5);

        var doorComponent = SEntMan.GetComponent<DoorComponent>(uid);
        var opened = doorComponent.OpenTimeOne + doorComponent.OpenTimeTwo;
        Assert.That(doorComponent.OpeningAnimationTime, Is.GreaterThan(opened),
            "This test needs a door whose opening animation outlasts its opening");

        await server.WaitPost(() => server.System<SharedDoorSystem>().StartOpening(uid));
        // Halfway between the door being open and its animation ending.
        var wait = opened + (doorComponent.OpeningAnimationTime - opened) / 2;
        await Pair.RunTicksSync((int)(wait.TotalSeconds * server.ResolveDependency<IGameTiming>().TickRate));

        await client.WaitAssertion(() => Assert.That(
            client.System<AnimationPlayerSystem>().HasRunningAnimation(ToClientUid(uid), DoorComponent.OpenKey),
            "The opening animation should still be running"));

        await server.WaitPost(() => server.System<SharedDoorSystem>().StartClosing(uid));
        await Pair.RunTicksSync(5);

        await client.WaitAssertion(() =>
        {
            var animationPlayerSystem = client.System<AnimationPlayerSystem>();
            var clientUid = ToClientUid(uid);
            Assert.That(animationPlayerSystem.HasRunningAnimation(clientUid, DoorComponent.CloseKey));
            Assert.That(animationPlayerSystem.HasRunningAnimation(clientUid, DoorComponent.OpenKey), Is.False,
                "The opening animation is still drawing over the closing one");
        });
    }

    /// <summary>
    ///     A door may be closed before its closing animation has ended, which must not fight the opening one.
    /// </summary>
    [Test]
    public async Task OpeningStopsALongerClosingAnimation()
    {
        var server = Pair.Server;
        var client = Pair.Client;
        var testMap = await Pair.CreateTestMap();

        var uid = EntityUid.Invalid;
        await server.WaitPost(() =>
        {
            uid = SEntMan.SpawnEntity(Airlock, testMap.GridCoords);
            server.System<SharedPowerReceiverSystem>().SetNeedsPower(uid, false);
        });
        await Pair.RunTicksSync(5);

        var doorComponent = SEntMan.GetComponent<DoorComponent>(uid);
        var closed = doorComponent.CloseTimeOne + doorComponent.CloseTimeTwo;
        Assert.That(doorComponent.ClosingAnimationTime, Is.GreaterThan(closed),
            "This test needs a door whose closing animation outlasts its closing");

        var tickRate = server.ResolveDependency<IGameTiming>().TickRate;
        await server.WaitPost(() => server.System<SharedDoorSystem>().StartOpening(uid));
        await Pair.RunTicksSync((int)((doorComponent.OpeningAnimationTime.TotalSeconds + 0.5) * tickRate));

        await server.WaitPost(() => server.System<SharedDoorSystem>().StartClosing(uid));
        // Halfway between the door being closed and its animation ending.
        var wait = closed + (doorComponent.ClosingAnimationTime - closed) / 2;
        await Pair.RunTicksSync((int)(wait.TotalSeconds * tickRate));

        await client.WaitAssertion(() => Assert.That(
            client.System<AnimationPlayerSystem>().HasRunningAnimation(ToClientUid(uid), DoorComponent.CloseKey),
            "The closing animation should still be running"));

        await server.WaitPost(() => server.System<SharedDoorSystem>().StartOpening(uid));
        await Pair.RunTicksSync(5);

        await client.WaitAssertion(() =>
        {
            var animationPlayerSystem = client.System<AnimationPlayerSystem>();
            var clientUid = ToClientUid(uid);
            Assert.That(animationPlayerSystem.HasRunningAnimation(clientUid, DoorComponent.OpenKey));
            Assert.That(animationPlayerSystem.HasRunningAnimation(clientUid, DoorComponent.CloseKey), Is.False,
                "The closing animation is still drawing over the opening one");
        });
    }

    /// <summary>
    ///     Spray painting only changes the door's RSI, so the effects have to be pointed again. The painted door must
    ///     then open and close without asking its new art for a state it lacks.
    /// </summary>
    [TestCaseSource(nameof(PaintingCases))]
    public async Task PaintingADoorChangesItsEffects(EntProtoId airlock, EntProtoId style, string styleRsi)
    {
        var server = Pair.Server;
        var client = Pair.Client;
        var prototypeManager = client.ResolveDependency<IPrototypeManager>();
        var testMap = await Pair.CreateTestMap();

        var uid = EntityUid.Invalid;
        await server.WaitPost(() =>
        {
            uid = SEntMan.SpawnEntity(airlock, testMap.GridCoords);
            server.System<SharedPowerReceiverSystem>().SetNeedsPower(uid, false);
        });
        await Pair.RunTicksSync(5);

        var before = default(ResPath);
        await client.WaitPost(() => before = EffectsPaths(ToClientUid(uid)).Single());

        // A test client never loads a prototype's sprite, which painting copies the RSI from.
        var resourceCache = client.ResolveDependency<IResourceCache>();
        await client.WaitPost(() =>
        {
            Assert.That(prototypeManager.Index<EntityPrototype>(style.Id).TryGetComponent<SpriteComponent>(out var styleSprite, CEntMan.ComponentFactory));
            client.System<SpriteSystem>().SetBaseRsi((EntityUid.Invalid, styleSprite), resourceCache.GetResource<RSIResource>(styleRsi).RSI);
        });

        await server.WaitPost(() => server.System<SharedAppearanceSystem>().SetData(uid, PaintableVisuals.Prototype, style.Id));
        await Pair.RunTicksSync(5);
        await client.WaitAssertion(() =>
        {
            AssertOwnEffects(prototypeManager, ToClientUid(uid), airlock);
            Assert.That(EffectsPaths(ToClientUid(uid)).Single(), Is.Not.EqualTo(before),
                "This test needs two styles with different effects");
        });

        var ticks = (int)((SEntMan.GetComponent<DoorComponent>(uid).OpeningAnimationTime.TotalSeconds + 0.5) *
                          server.ResolveDependency<IGameTiming>().TickRate);

        await server.WaitPost(() => server.System<SharedDoorSystem>().StartOpening(uid));
        await Pair.RunTicksSync(ticks);
        await client.WaitAssertion(() => AssertOwnEffects(prototypeManager, ToClientUid(uid), airlock));

        await server.WaitPost(() => server.System<SharedDoorSystem>().StartClosing(uid));
        await Pair.RunTicksSync(ticks);
        await client.WaitAssertion(() => AssertOwnEffects(prototypeManager, ToClientUid(uid), airlock));
    }

    /// <summary>
    ///     The open maintenance panel slides with the door and stays where it ended up, rather than hanging where it
    ///     was on the closed door.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task MaintenancePanelFollowsTheDoor(bool firelock)
    {
        var server = Pair.Server;
        var client = Pair.Client;
        var testMap = await Pair.CreateTestMap();

        var uid = EntityUid.Invalid;
        await server.WaitPost(() =>
        {
            uid = SEntMan.SpawnEntity(firelock ? Firelock : Airlock, testMap.GridCoords);
            server.System<SharedPowerReceiverSystem>().SetNeedsPower(uid, false);
        });
        await Pair.RunTicksSync(5);

        var doorSystem = server.System<SharedDoorSystem>();
        if (firelock)
        {
            // Firelocks start open.
            await AssertPanelState("panel_open_door", "while open");
            await server.WaitPost(() => doorSystem.StartClosing(uid));
            await Pair.RunTicksSync(Ticks(SEntMan.GetComponent<DoorComponent>(uid).ClosingAnimationTime));
        }

        await AssertPanelState("panel_open", "while closed");

        await server.WaitPost(() => doorSystem.StartOpening(uid));
        await Pair.RunTicksSync(5);
        await AssertPanelState("panel_opening", "while opening");

        await Pair.RunTicksSync(Ticks(SEntMan.GetComponent<DoorComponent>(uid).OpeningAnimationTime));
        await AssertPanelState("panel_open_door", "once it has opened");
        return;

        int Ticks(TimeSpan time)
        {
            return (int)((time.TotalSeconds + 0.5) * server.ResolveDependency<IGameTiming>().TickRate);
        }

        async Task AssertPanelState(string expected, string when)
        {
            await client.WaitAssertion(() =>
            {
                var clientUid = ToClientUid(uid);
                var spriteComponent = CEntMan.GetComponent<SpriteComponent>(clientUid);
                Assert.That(client.System<SpriteSystem>().TryGetLayer((clientUid, spriteComponent), WiresVisualLayers.MaintenancePanel, out var layer, logMissing: true));
                Assert.That(layer!.State.Name, Is.EqualTo(expected), when);
            });
        }
    }

    /// <summary>
    ///     Nothing about an idle door is worth a light, whether it is closed or open.
    /// </summary>
    [TestCaseSource(nameof(IdleCases))]
    public async Task IdleDoorShowsNoLights(EntProtoId airlock)
    {
        var server = Pair.Server;
        var client = Pair.Client;
        var testMap = await Pair.CreateTestMap();

        var uid = EntityUid.Invalid;
        await server.WaitPost(() =>
        {
            uid = SEntMan.SpawnEntity(airlock, testMap.GridCoords);
            server.System<SharedPowerReceiverSystem>().SetNeedsPower(uid, false);
        });
        await Pair.RunTicksSync(5);

        await AssertDark("closed");

        await server.WaitPost(() => server.System<SharedDoorSystem>().StartOpening(uid));
        var openingTime = SEntMan.GetComponent<DoorComponent>(uid).OpeningAnimationTime.TotalSeconds;
        await Pair.RunTicksSync((int)((openingTime + 0.5) * server.ResolveDependency<IGameTiming>().TickRate));
        Assert.That(SEntMan.GetComponent<DoorComponent>(uid).State, Is.EqualTo(DoorState.Open));
        await AssertDark("open");
        return;

        async Task AssertDark(string when)
        {
            await client.WaitAssertion(() =>
            {
                var clientUid = ToClientUid(uid);
                var spriteComponent = CEntMan.GetComponent<SpriteComponent>(clientUid);
                Assert.That(client.System<SpriteSystem>().TryGetLayer((clientUid, spriteComponent), DoorVisualLayers.BaseUnlit, out var layer, logMissing: true));
                Assert.That(layer!.Visible, Is.False, $"The lights are on while the door is {when}");
            });
        }
    }

    /// <summary>
    ///     The Destiny styles are added to the spray painter by a partial prototype.
    /// </summary>
    [Test]
    public async Task SprayPainterOffersBothAirlockSets()
    {
        var server = Pair.Server;
        await server.WaitAssertion(() =>
        {
            var groups = server.ResolveDependency<IPrototypeManager>().Index(AirlockCategory).Groups;
            Assert.That(groups, Does.Contain(UpstreamGroup));
            Assert.That(groups, Does.Contain(DestinyGroup));
        });
    }

    /// <summary>
    ///     The game cuts a door animation off at its animation time.
    /// </summary>
    private void AssertAnimationsFit(EntityUid uid, string prototypeId)
    {
        var rsi = CEntMan.GetComponent<SpriteComponent>(uid).BaseRSI!;
        if (!IsForkSprite(rsi.Path))
            return;

        var doorComponent = CEntMan.GetComponent<DoorComponent>(uid);
        AssertFits(doorComponent.OpeningSpriteState, doorComponent.OpeningAnimationTime);
        AssertFits(doorComponent.ClosingSpriteState, doorComponent.ClosingAnimationTime);

        void AssertFits(string stateName, TimeSpan animationTime)
        {
            Assert.That(rsi.TryGetState(stateName, out var state), $"{prototypeId}: {rsi.Path} lacks {stateName}");
            if (state != null)
            {
                Assert.That(state.AnimationLength, Is.LessThanOrEqualTo((float)animationTime.TotalSeconds + 0.01f),
                    $"{prototypeId}: {stateName} is cut off");
            }
        }
    }

    private static bool IsForkSprite(ResPath path)
    {
        return SpriteDirectories.Any(directory => path.ToString().StartsWith(directory));
    }

    private IEnumerable<ResPath> EffectsPaths(EntityUid uid)
    {
        return CEntMan.GetComponent<SpriteComponent>(uid).AllLayers
            .Select(layer => layer.Rsi?.Path)
            .Where(path => path is { } layerPath && IsForkSprite(layerPath) && layerPath.Directory.Filename == "Effects")
            .Select(path => path!.Value)
            .Distinct();
    }

    private void AssertOwnEffects(IPrototypeManager prototypeManager, EntityUid uid, string prototypeId)
    {
        var spriteComponent = CEntMan.GetComponent<SpriteComponent>(uid);
        foreach (var layer in spriteComponent.AllLayers)
        {
            if (layer.ActualRsi is { } rsi && layer.RsiState.IsValid)
                Assert.That(rsi.TryGetState(layer.RsiState, out _), $"{prototypeId}: {rsi.Path} lacks {layer.RsiState}");
        }

        var doorPath = spriteComponent.BaseRSI!.Path;
        var mapping = prototypeManager.EnumeratePrototypes<KsDoorEffectsPrototype>()
            .SingleOrDefault(effects => effects.Doors.Contains(doorPath));

        // A door with its own overlays, outside the fork's airlock sprites.
        if (!IsForkSprite(doorPath))
        {
            Assert.That(EffectsPaths(uid), Is.Empty, $"{prototypeId} inherits another door's overlays");
            return;
        }

        if (mapping == null)
        {
            Assert.Fail($"{prototypeId}: {doorPath} has no ksDoorEffects entry, see airlock_sprites.py and " +
                        "destiny_doors.py in Tools/_KS14");
            return;
        }

        Assert.That(EffectsPaths(uid), Is.EqualTo(new[] { mapping.Effects }), prototypeId);
    }
}
