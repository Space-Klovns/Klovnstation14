#nullable enable
using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.DoAfter;
using Content.Shared.Doors.Components;
using Content.Shared.Prying.Components;
using Content.Shared.Prying.Systems;
using Content.Shared.Tools;
using Content.Shared.Tools.Components;
using Content.Shared.Tools.Systems;
using Content.Shared.Weapons.Melee;
using Content.Shared.Wires;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Tools;

/// <summary>
///     Instant tools: screwdrivers and the power drill finish every use at once; crowbars, jaws and the fire axe pry floors
///         and anything but a powered airlock at once; and a long tool use has its operating sound. The changes to the
///         upstream tools are partials (<c>_KS14/Entities/Objects/Tools/Partials/</c>).
/// </summary>
public sealed class KsInstantToolsTest : InteractionTest
{
    private const string Drill = "PowerDrill";
    private const string Jaws = "JawsOfLife";
    private const string FireAxe = "FireAxe";
    private const string SyndicateJaws = "SyndicateJawsOfLife";
    private const string Apc = "APCBasic";
    private const string Anchorable = "KsInstantToolsTestAnchorable";
    private const string LoudTool = "KsInstantToolsTestLoudTool";
    private const string LoopingTool = "KsInstantToolsTestLoopingTool";
    private const string ZeroSpeedTool = "KsInstantToolsTestZeroSpeedTool";
    private const string NegativeSpeedTool = "KsInstantToolsTestNegativeSpeedTool";
    private const string User = "MobHuman";
    private const string OperatingSound = "/Audio/Effects/saw.ogg";
    private static readonly ProtoId<ToolQualityPrototype> AnchoringQuality = "Anchoring";
    private static readonly ProtoId<ToolQualityPrototype> ScrewingQuality = "Screwing";
    private static readonly ProtoId<ToolQualityPrototype> PryingQuality = "Prying";

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  id: {Anchorable}
  components:
  - type: Transform
    anchored: false
  - type: Physics
    bodyType: Static
  - type: Anchorable

- type: entity
  parent: BaseItem
  id: {LoudTool}
  components:
  - type: Tool
    qualities:
    - Screwing
    ksOperatingSound:
      path: {OperatingSound}

- type: entity
  parent: {LoudTool}
  id: {LoopingTool}
  components:
  - type: Tool
    ksOperatingSound:
      path: {OperatingSound}
      params:
        loop: true

- type: entity
  parent: BaseItem
  id: {ZeroSpeedTool}
  components:
  - type: Tool
    qualities:
    - Screwing
    speedModifier: 0

- type: entity
  parent: {ZeroSpeedTool}
  id: {NegativeSpeedTool}
  components:
  - type: Tool
    speedModifier: -1
";

    /// <summary>
    ///     Each partial applied, and the prototype kept upstream's data: a partial that stopped applying, or that replaced
    ///         the prototype, would otherwise look the same.
    /// </summary>
    [Test]
    public async Task PartialsKeepUpstreamData()
    {
        await Server.WaitAssertion(() =>
        {
            var screwdriver = ProtoComp<ToolComponent>(Screw);
            Assert.That(screwdriver.SpeedModifier, Is.Zero);
            Assert.That(screwdriver.Qualities, Does.Contain(ScrewingQuality));
            Assert.That(screwdriver.UseSound, Is.Not.Null);

            Assert.That(ProtoComp<ToolComponent>(Drill).SpeedModifier, Is.Zero);
            Assert.That(ProtoHasComp<MultipleToolComponent>(Drill), Is.True, "the drill is still upstream's multiple tool");

            var crowbarTool = ProtoComp<ToolComponent>(Pry);
            Assert.That(crowbarTool.KsOperatingSound, Is.Not.Null);
            Assert.That(crowbarTool.UseSound, Is.Not.Null);
            Assert.That(crowbarTool.Qualities, Does.Contain(PryingQuality));
            Assert.That(ProtoComp<ToolTileCompatibleComponent>(Pry).Delay, Is.EqualTo(TimeSpan.Zero));
            var crowbarPrying = ProtoComp<PryingComponent>(Pry);
            Assert.That(crowbarPrying.KsInstantUnpowered, Is.True);
            Assert.That(crowbarPrying.KsCanHoldDoors, Is.True);

            Assert.That(ProtoComp<ToolTileCompatibleComponent>(Jaws).Delay, Is.EqualTo(TimeSpan.Zero));
            var jawsPrying = ProtoComp<PryingComponent>(Jaws);
            Assert.That(jawsPrying.KsInstantUnpowered, Is.True);
            Assert.That(jawsPrying.KsCanHoldDoors, Is.True);
            Assert.That(jawsPrying.PryPowered, Is.True, "upstream's jaws pry powered doors");

            var syndicateJawsPrying = ProtoComp<PryingComponent>(SyndicateJaws);
            Assert.That(syndicateJawsPrying.KsInstantUnpowered, Is.True, "inherited from the jaws");
            Assert.That(syndicateJawsPrying.Force, Is.True, "upstream's syndicate jaws force doors");

            Assert.That(ProtoComp<ToolTileCompatibleComponent>(FireAxe).Delay, Is.EqualTo(TimeSpan.Zero));
            var fireAxePrying = ProtoComp<PryingComponent>(FireAxe);
            Assert.That(fireAxePrying.KsInstantUnpowered, Is.True);
            Assert.That(fireAxePrying.KsCanHoldDoors, Is.False);
            Assert.That(ProtoHasComp<MeleeWeaponComponent>(FireAxe), Is.True, "the fire axe is still upstream's weapon");
        });
    }

    [TestCase(Drill)]
    [TestCase(Screw)]
    [TestCase(ZeroSpeedTool)]
    [TestCase(NegativeSpeedTool)]
    public async Task ScrewsAtOnce(string tool)
    {
        await SpawnTarget(Airlock);
        Assert.That(Comp<WiresPanelComponent>().Open, Is.False);

        await InteractUsing(tool, awaitDoAfters: false);

        Assert.That(ActiveDoAfters, Is.Empty, $"The {tool} started a do-after.");
        Assert.That(Comp<WiresPanelComponent>().Open, Is.True, $"The {tool} did not open the panel at once.");
    }

    [Test]
    public async Task WrenchStillTakesTime()
    {
        await SpawnTarget(Anchorable);
        await InteractUsing(Wrench, awaitDoAfters: false);

        Assert.That(ActiveDoAfters.Count(), Is.EqualTo(1), "A plain wrench became instant.");
        AssertAnchored(false);
    }

    [Test]
    public async Task DrillAnchorsAtOnce()
    {
        await SpawnTarget(Anchorable);
        var drill = await PlaceInHands(Drill);

        // Switch the drill from screwing to its bolt bit.
        await Server.WaitPost(() =>
        {
            var toolSystem = SEntMan.System<SharedToolSystem>();
            var uid = ToServer(drill);
            while (!toolSystem.HasQuality(uid, AnchoringQuality))
            {
                toolSystem.CycleMultipleTool(uid);
            }
        });

        await Interact(awaitDoAfters: false);
        Assert.That(ActiveDoAfters, Is.Empty, "The drill started a do-after.");
        AssertAnchored();

        await Interact(awaitDoAfters: false);
        Assert.That(ActiveDoAfters, Is.Empty, "The drill started a do-after.");
        AssertAnchored(false);
    }

    [TestCase(Pry)]
    [TestCase(FireAxe)]
    public async Task PriesUnpoweredAirlockAtOnce(string tool)
    {
        await SpawnTarget(Airlock);
        Assert.That(Comp<AirlockComponent>().Powered, Is.False);

        await InteractUsing(tool, awaitDoAfters: false);

        Assert.That(ActiveDoAfters, Is.Empty, $"The {tool} started a do-after.");
        Assert.That(Comp<DoorComponent>().State, Is.AnyOf(DoorState.Opening, DoorState.Open));
    }

    [TestCase(Pry)]
    [TestCase(Jaws)]
    [TestCase(FireAxe)]
    public async Task PriesFloorAtOnce(string tool)
    {
        await SetTile(Floor);
        await InteractUsing(tool, awaitDoAfters: false);

        Assert.That(ActiveDoAfters, Is.Empty, $"The {tool} started a do-after.");
        await AssertTile(Plating);
    }

    [Test]
    public async Task JawsStillTakeTimeOnPoweredAirlock()
    {
        await SpawnTarget(Airlock);
        await SpawnEntity(Apc, SEntMan.GetCoordinates(TargetCoords));
        await RunTicks(1);
        Assert.That(Comp<AirlockComponent>().Powered, Is.True);

        await InteractUsing(Jaws, awaitDoAfters: false);

        Assert.That(ActiveDoAfters.Count(), Is.EqualTo(1), "Jaws pried a powered airlock at once.");
        Assert.That(Comp<DoorComponent>().State, Is.EqualTo(DoorState.Closed));
    }

    /// <summary>
    ///     <see cref="ToolComponent.KsOperatingSound"/> plays as a use of at least
    ///         <see cref="SharedToolSystem.KsOperatingSoundMinimumDelay"/> starts, and not for a shorter one.
    /// </summary>
    [TestCase(0d, true)]
    [TestCase(-0.1d, false)]
    public async Task OperatingSoundPlaysOnlyForLongUses(double offsetSeconds, bool expected)
    {
        var tool = await PlaceInHands(LoudTool);
        var delay = SharedToolSystem.KsOperatingSoundMinimumDelay + TimeSpan.FromSeconds(offsetSeconds);

        await Server.WaitAssertion(() =>
        {
            var toolSystem = SEntMan.System<SharedToolSystem>();
            // Any serialisable do-after event does: nothing waits for this one to finish.
            toolSystem.UseTool(ToServer(tool), SPlayer, null, delay, new[] { ScrewingQuality }, new DoorPryDoAfterEvent(), out var doAfterId);
            Assert.That(doAfterId, Is.Not.Null, "The use did not start.");

            Assert.That(OperatingSoundCount(), Is.EqualTo(expected ? 1 : 0), $"Operating sound for a use taking {delay.TotalSeconds} s.");
        });
    }

    public enum UseEnding
    {
        Completed,
        Cancelled,
        ToolDeleted,
        UserDeleted,
    }

    /// <summary>
    ///     A looping <see cref="ToolComponent.KsOperatingSound"/> plays until the use is over, however it ends. The sound
    ///         is on the target, which outlives the tool and the user, so nothing else would stop it.
    /// </summary>
    [Test]
    public async Task LoopingOperatingSoundStopsWithTheUse([Values] UseEnding ending)
    {
        var (user, tool, doAfterId) = await StartLongUse(LoopingTool);

        await RunSeconds((float)SharedToolSystem.KsOperatingSoundMinimumDelay.TotalSeconds - 0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<SharedDoAfterSystem>().IsRunning(doAfterId), Is.True, "The use ended early.");
            Assert.That(OperatingSoundCount(), Is.EqualTo(1), "The sound stopped before the use ended.");

            switch (ending)
            {
                case UseEnding.Cancelled:
                    SEntMan.System<SharedDoAfterSystem>().Cancel(doAfterId);
                    break;
                case UseEnding.ToolDeleted:
                    SEntMan.DeleteEntity(tool);
                    break;
                case UseEnding.UserDeleted:
                    SEntMan.DeleteEntity(user);
                    break;
            }
        });

        if (ending == UseEnding.Completed)
            await RunSeconds(1f);
        else
            await RunTicks(3);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(STarget), Is.True);
            Assert.That(OperatingSoundCount(), Is.Zero, $"The sound still loops after the use ended: {ending}.");
        });
    }

    /// <summary>
    ///     One that doesn't loop plays out, even if the use is cancelled.
    /// </summary>
    [Test]
    public async Task OneShotOperatingSoundOutlivesACancelledUse()
    {
        var (_, _, doAfterId) = await StartLongUse(LoudTool);
        await Server.WaitPost(() => SEntMan.System<SharedDoAfterSystem>().Cancel(doAfterId));
        await RunTicks(3);

        await Server.WaitAssertion(() => Assert.That(OperatingSoundCount(), Is.EqualTo(1)));
    }

    /// <summary>
    ///     Someone other than the player, who can be deleted, starts using a tool on the target for long enough to have
    ///         an operating sound.
    /// </summary>
    private async Task<(EntityUid User, EntityUid Tool, DoAfterId DoAfterId)> StartLongUse(string toolPrototype)
    {
        await SpawnTarget(Anchorable);
        var user = EntityUid.Invalid;
        var tool = EntityUid.Invalid;
        DoAfterId? doAfterId = null;

        await Server.WaitAssertion(() =>
        {
            var coordinates = SEntMan.GetCoordinates(PlayerCoords);
            user = SEntMan.SpawnEntity(User, coordinates);
            tool = SEntMan.SpawnEntity(toolPrototype, coordinates);
            Assert.That(HandSys.TryPickupAnyHand(user, tool, checkActionBlocker: false), Is.True);

            SEntMan.System<SharedToolSystem>().UseTool(tool,
                user,
                STarget,
                SharedToolSystem.KsOperatingSoundMinimumDelay,
                new[] { ScrewingQuality },
                new DoorPryDoAfterEvent(),
                out doAfterId);
            Assert.That(doAfterId, Is.Not.Null, "The use did not start.");
            Assert.That(OperatingSoundCount(), Is.EqualTo(1), "The sound did not start.");
        });

        return (user, tool, doAfterId!.Value);
    }

    private int OperatingSoundCount()
    {
        return SEntMan.AllEntities<AudioComponent>().Count(audio => audio.Comp.FileName == OperatingSound);
    }

    private T ProtoComp<T>(EntProtoId id) where T : IComponent, new()
    {
        Assert.That(ProtoMan.Index(id).TryComp(out T? component, Factory), Is.True, $"{id} should have a {typeof(T).Name}");
        return component!;
    }

    private bool ProtoHasComp<T>(EntProtoId id) where T : IComponent, new()
    {
        return ProtoMan.Index(id).HasComp<T>(Factory);
    }
}
