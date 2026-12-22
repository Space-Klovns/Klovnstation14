#nullable enable
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._KS14.Doors;
using Content.Shared._KS14.Doors.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Prying.Components;
using Content.Shared.Tools;
using Content.Shared.Tools.Components;
using Content.Shared.Tools.Systems;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Melee;
using Content.Shared.Wires;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.Doors;

/// <summary>
///     Instant tools: screwdrivers and the power drill finish every use at once; crowbars, jaws and the fire axe pry floors
///         and anything but a powered airlock at once; and crowbars and jaws can hold a door open while their holder stays
///         beside it. The changes to the upstream tools are partials (<c>_KS14/Entities/Objects/Tools/Partials/</c>).
/// </summary>
[TestOf(typeof(KsDoorHoldOpenSystem))]
public sealed class KsInstantToolsTest : InteractionTest
{
    private const string Drill = "PowerDrill";
    private const string Jaws = "JawsOfLife";
    private const string FireAxe = "FireAxe";
    private const string SyndicateJaws = "SyndicateJawsOfLife";
    private const string Firelock = "Firelock";
    private const string Apc = "APCBasic";
    private const string Anchorable = "KsInstantToolsTestAnchorable";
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
            Assert.That(screwdriver.KsInstant, Is.True);
            Assert.That(screwdriver.Qualities, Does.Contain(ScrewingQuality));
            Assert.That(screwdriver.UseSound, Is.Not.Null);

            Assert.That(ProtoComp<ToolComponent>(Drill).KsInstant, Is.True);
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

    [Test]
    public async Task CrowbarHoldsFirelockAgainstPressure()
    {
        await SpawnTarget(Firelock);
        var door = ToServer(Target!.Value);
        Assert.That(Comp<DoorComponent>().State, Is.EqualTo(DoorState.Open));

        await PlaceInHands(Pry);
        await UseHoldVerb(door);
        Assert.That(SEntMan.HasComponent<KsDoorHeldOpenComponent>(door), "The verb did not start holding.");

        var firelockSystem = SEntMan.System<SharedFirelockSystem>();
        await Server.WaitAssertion(() =>
        {
            Comp<FirelockComponent>().Pressure = true;
            Assert.That(firelockSystem.EmergencyPressureStop(door), Is.False, "A held firelock shut on a pressure alarm.");
        });
        await RunTicks(5);
        Assert.That(Comp<DoorComponent>().State, Is.EqualTo(DoorState.Open));

        // Walking off lets go, and the firelock shuts on the hazard it is holding back.
        await Server.WaitPost(() => Transform.SetCoordinates(SPlayer, SEntMan.GetCoordinates(PlayerCoords).Offset(new Vector2(-4f, 0f))));
        await RunTicks(2);

        Assert.That(SEntMan.HasComponent<KsDoorHeldOpenComponent>(door), Is.False, "Walking away did not let go.");
        Assert.That(Comp<DoorComponent>().State, Is.AnyOf(DoorState.Closing, DoorState.Closed));
    }

    [Test]
    public async Task JawsHoldPoweredAirlockPastAutoClose()
    {
        await SpawnTarget(Airlock);
        var door = ToServer(Target!.Value);
        await SpawnEntity(Apc, SEntMan.GetCoordinates(TargetCoords));
        await RunTicks(1);

        var jaws = await PlaceInHands(Jaws);
        await UseHoldVerb(door);
        await AwaitDoAfters();
        Assert.That(SEntMan.HasComponent<KsDoorHeldOpenComponent>(door), "Holding did not start once the pry finished.");

        var tickRate = (float) Server.ResolveDependency<IGameTiming>().TickRate;
        var autoClose = Comp<AirlockComponent>().AutoCloseDelay + Comp<DoorComponent>().OpenTimeOne + Comp<DoorComponent>().OpenTimeTwo;
        await RunTicks((int) ((float) autoClose.TotalSeconds * 2f * tickRate));
        Assert.That(Comp<DoorComponent>().State, Is.EqualTo(DoorState.Open), "A held airlock closed itself.");

        // Losing the jaws lets go, and the airlock closes on its own again.
        await Delete(ToServer(jaws));
        Assert.That(SEntMan.HasComponent<KsDoorHeldOpenComponent>(door), Is.False, "Losing the jaws did not let go.");

        for (var i = 0; i < 10 * tickRate && Comp<DoorComponent>().State == DoorState.Open; i++)
        {
            await RunTicks(1);
        }
        Assert.That(Comp<DoorComponent>().State, Is.Not.EqualTo(DoorState.Open), "The airlock never closed after being let go.");
    }

    [Test]
    public async Task ReleaseVerbLetsGo()
    {
        await SpawnTarget(Firelock);
        var door = ToServer(Target!.Value);

        await PlaceInHands(Pry);
        await UseHoldVerb(door);
        Assert.That(SEntMan.HasComponent<KsDoorHeldOpenComponent>(door), "The verb did not start holding.");

        await UseVerb(door, "ks-door-hold-open-verb-release");
        Assert.That(SEntMan.HasComponent<KsDoorHeldOpenComponent>(door), Is.False, "The release verb did not let go.");
        Assert.That(Comp<DoorComponent>().State, Is.EqualTo(DoorState.Open), "A firelock with no hazard shut on release.");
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

    private Task UseHoldVerb(EntityUid door)
    {
        return UseVerb(door, "ks-door-hold-open-verb");
    }

    private async Task UseVerb(EntityUid door, string textLocId)
    {
        await Server.WaitPost(() =>
        {
            var verbSystem = SEntMan.System<SharedVerbSystem>();
            var verbs = verbSystem.GetLocalVerbs(door, SPlayer, typeof(AlternativeVerb));
            var verb = verbs.Single(candidate => candidate.Text == Loc.GetString(textLocId));
            verbSystem.ExecuteVerb(verb, SPlayer, door);
        });
        await RunTicks(1);
    }
}
