using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.Client._KS14.Doors;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Doors;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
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
    private const string UpstreamDirectory = "/Textures/Structures/Doors/Airlocks/";
    private const string EffectsDirectory = "/Textures/_KS14/Structures/Doors/Airlocks/Effects/";

    private readonly EntProtoId _plainGlassAirlock = "AirlockGlass";
    private readonly EntProtoId _longOpeningAirlock = "AirlockShuttle";

    private static readonly ResPath PaintedDoorRsi =
        new("/Textures/_KS14/Structures/Doors/Airlocks/Glass/cargo.rsi");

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
        await server.WaitPost(() => uid = SEntMan.SpawnEntity(_longOpeningAirlock, testMap.GridCoords));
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
    ///     Spray painting only changes the door's RSI, so the effects have to be pointed again.
    /// </summary>
    [Test]
    public async Task ChangingTheDoorSpriteChangesTheEffects()
    {
        var client = Pair.Client;
        var prototypeManager = client.ResolveDependency<IPrototypeManager>();
        var resourceCache = client.ResolveDependency<IResourceCache>();

        await client.WaitAssertion(() =>
        {
            var uid = CSpawn(_plainGlassAirlock);
            var before = EffectsPaths(uid).Single();

            var paintedRsi = resourceCache.GetResource<RSIResource>(PaintedDoorRsi).RSI;
            client.System<SpriteSystem>().SetBaseRsi(uid, paintedRsi);
            client.System<KsDoorEffectsSystem>().Refresh(uid);

            AssertOwnEffects(prototypeManager, uid, _plainGlassAirlock);
            Assert.That(EffectsPaths(uid).Single(), Is.Not.EqualTo(before),
                "This test needs two styles with different effects");

            CEntMan.DeleteEntity(uid);
        });
    }

    /// <summary>
    ///     The game cuts a door animation off at its animation time.
    /// </summary>
    private void AssertAnimationsFit(EntityUid uid, string prototypeId)
    {
        var rsi = CEntMan.GetComponent<SpriteComponent>(uid).BaseRSI!;
        if (!rsi.Path.ToString().Contains("_KS14/Structures/Doors/Airlocks/"))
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

    private IEnumerable<ResPath> EffectsPaths(EntityUid uid)
    {
        return CEntMan.GetComponent<SpriteComponent>(uid).AllLayers
            .Select(layer => layer.Rsi?.Path)
            .Where(path => path?.ToString().StartsWith(EffectsDirectory) == true)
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
        if (!doorPath.ToString().Contains("_KS14/Structures/Doors/Airlocks/"))
        {
            Assert.That(EffectsPaths(uid), Is.Empty, $"{prototypeId} inherits another door's overlays");
            return;
        }

        if (mapping == null)
        {
            Assert.Fail($"{prototypeId}: {doorPath} has no ksDoorEffects entry, see Tools/_KS14/airlock_sprites.py");
            return;
        }

        Assert.That(EffectsPaths(uid), Is.EqualTo(new[] { mapping.Effects }), prototypeId);
    }
}
