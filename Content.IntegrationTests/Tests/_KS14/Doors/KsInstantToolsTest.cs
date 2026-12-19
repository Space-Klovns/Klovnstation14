#nullable enable
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._KS14.Doors;
using Content.Shared._KS14.Doors.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Tools;
using Content.Shared.Tools.Components;
using Content.Shared.Tools.Systems;
using Content.Shared.Verbs;
using Content.Shared.Wires;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.Doors;

/// <summary>
///     Instant tools: a power drill screws and wrenches at once, so does a screwdriver, a crowbar, jaws and fire axe pry doors and floors at once, and a crowbar can hold a door open
///         while its holder stays beside it.
/// </summary>
[TestOf(typeof(KsDoorHoldOpenSystem))]
public sealed class KsInstantToolsTest : InteractionTest
{
    private const string Drill = "PowerDrill";
    private const string Jaws = "JawsOfLife";
    private const string FireAxe = "FireAxe";
    private static readonly ProtoId<ToolQualityPrototype> AnchoringQuality = "Anchoring";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsInstantToolsTestAnchorable
  components:
  - type: Transform
    anchored: false
  - type: Physics
    bodyType: Static
  - type: Anchorable
";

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
        await SpawnTarget("KsInstantToolsTestAnchorable");
        await InteractUsing(Wrench, awaitDoAfters: false);

        Assert.That(ActiveDoAfters.Count(), Is.EqualTo(1), "A plain wrench became instant.");
        AssertAnchored(false);
    }

    [Test]
    public async Task DrillAnchorsAtOnce()
    {
        await SpawnTarget("KsInstantToolsTestAnchorable");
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
        Assert.That(Comp<DoorComponent>().State, Is.EqualTo(DoorState.Opening));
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
        await SpawnEntity("APCBasic", SEntMan.GetCoordinates(TargetCoords));
        await RunTicks(1);
        Assert.That(Comp<AirlockComponent>().Powered, Is.True);

        await InteractUsing(Jaws, awaitDoAfters: false);

        Assert.That(ActiveDoAfters.Count(), Is.EqualTo(1), "Jaws pried a powered airlock at once.");
        Assert.That(Comp<DoorComponent>().State, Is.EqualTo(DoorState.Closed));
    }

    [Test]
    public async Task CrowbarHoldsFirelockAgainstPressure()
    {
        await SpawnTarget("Firelock");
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
        await SpawnEntity("APCBasic", SEntMan.GetCoordinates(TargetCoords));
        await RunTicks(1);

        var jaws = await PlaceInHands(Jaws);
        await UseHoldVerb(door);
        await AwaitDoAfters();
        Assert.That(SEntMan.HasComponent<KsDoorHeldOpenComponent>(door), "Holding did not start once the pry finished.");

        var tickRate = (float) Server.ResolveDependency<IGameTiming>().TickRate;
        var autoClose = Comp<AirlockComponent>().AutoCloseDelay + Comp<DoorComponent>().OpenTimeOne + Comp<DoorComponent>().OpenTimeTwo;
        await RunTicks((int) ((float) autoClose.TotalSeconds * 2f * tickRate));
        Assert.That(Comp<DoorComponent>().State, Is.EqualTo(DoorState.Open), "A held airlock closed itself.");

        // Putting the jaws away lets go, and the airlock closes on its own again.
        await Delete(ToServer(jaws));
        Assert.That(SEntMan.HasComponent<KsDoorHeldOpenComponent>(door), Is.False, "Dropping the jaws did not let go.");

        for (var i = 0; i < 10 * tickRate && Comp<DoorComponent>().State == DoorState.Open; i++)
        {
            await RunTicks(1);
        }
        Assert.That(Comp<DoorComponent>().State, Is.Not.EqualTo(DoorState.Open), "The airlock never closed after being let go.");
    }

    private async Task UseHoldVerb(EntityUid door)
    {
        await Server.WaitPost(() =>
        {
            var verbSystem = SEntMan.System<SharedVerbSystem>();
            var verbs = verbSystem.GetLocalVerbs(door, SPlayer, typeof(AlternativeVerb));
            var hold = verbs.Single(verb => verb.Text == Loc.GetString("ks-door-hold-open-verb"));
            verbSystem.ExecuteVerb(hold, SPlayer, door);
        });
        await RunTicks(1);
    }
}
