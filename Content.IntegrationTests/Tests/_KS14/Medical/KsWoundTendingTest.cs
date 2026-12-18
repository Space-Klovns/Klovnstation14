#nullable enable
using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Construction.Components;
using Content.Shared._KS14.ConstructionEdgeDialogue;
using Content.Shared._KS14.Klovnmed.WoundTending;
using Content.Shared.Examine;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Medical;

/// <summary>
///     Wound tending: a tool made for it, used on a patient whose wound is open, heals one entry a step and keeps going
///         until it's done; a tool that only stands in for one tends through the verb, and using it on the patient is
///         left to construction. Mechanism tests, on their own graph, patient and tools.
/// </summary>
[TestOf(typeof(KsWoundTendingSystem))]
public sealed class KsWoundTendingTest : InteractionTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: constructionGraph
  id: KsTestWoundTendingGraph
  start: closed
  graph:
  - node: closed
  - node: open
    edges:
    - to: amputated
      steps:
      - tool: Cutting
  - node: amputated

- type: entity
  id: KsTestWoundTendingPatient
  components:
  - type: Damageable
  - type: Injurable
    damageContainer: Biological
  - type: Construction
    graph: KsTestWoundTendingGraph
    node: closed
  - type: KsWoundTending
    nodes:
    - open
    delay: 0.5
    entries:
    - group: Brute
      quality: Clamping
      substitutes:
        Cutting: 1.5
    - group: Toxin
      types:
      - Poison
      quality: Detoxification

- type: entity
  id: KsTestWoundTendingClamp
  components:
  - type: Item
  - type: Tool
    qualities:
    - Clamping

- type: entity
  id: KsTestWoundTendingDetoxClamp
  components:
  - type: Item
  - type: Tool
    qualities:
    - Clamping
    - Detoxification

- type: entity
  id: KsTestWoundTendingCutters
  components:
  - type: Item
  - type: Tool
    qualities:
    - Cutting
";

    private const string PatientProto = "KsTestWoundTendingPatient";
    private const string ClampProto = "KsTestWoundTendingClamp";
    private const string DetoxClampProto = "KsTestWoundTendingDetoxClamp";
    private const string CuttersProto = "KsTestWoundTendingCutters";
    private readonly ProtoId<DamageTypePrototype> _blunt = "Blunt";
    private readonly ProtoId<DamageTypePrototype> _poison = "Poison";
    private readonly ProtoId<DamageTypePrototype> _radiation = "Radiation";

    private const string OpenNode = "open";
    private const string ClosedNode = "closed";
    private const string AmputatedNode = "amputated";

    /// <summary>
    ///     A generous cap on how long a state takes to reach the client, which only ends a failing test sooner.
    /// </summary>
    private const int MaxTicksToReachClient = 100;

    /// <summary>
    ///     Slack on top of the time tending should take, for do-afters starting and ending between ticks.
    /// </summary>
    private const float TendingSecondsMargin = 2f;

    private KsWoundTendingComponent TendingComponent => SEntMan.GetComponent<KsWoundTendingComponent>(STarget!.Value);

    /// <summary>
    ///     Several steps' worth of the first entry's healing, so a single step can't finish the job.
    /// </summary>
    private FixedPoint2 SeveralSteps => TendingComponent.Entries[0].Amount * 4;

    private async Task SetNode(string node)
    {
        await Server.WaitPost(() => SConstruction.ChangeNode(STarget!.Value, null, node, true, null));

        // Until the client has the server's state, rather than a guess at how long that takes.
        var serverEnabled = TendingComponent.Enabled;
        for (var tick = 0; tick < MaxTicksToReachClient; tick++)
        {
            if (CEntMan.TryGetComponent(CTarget, out KsWoundTendingComponent? clientComponent) &&
                clientComponent.Enabled == serverEnabled)
                return;

            await RunTicks(1);
        }

        Assert.Fail($"the client never saw the wound {(serverEnabled ? "open" : "closed")}");
    }

    private async Task Damage(params (ProtoId<DamageTypePrototype> Type, FixedPoint2 Amount)[] damage)
    {
        await Server.WaitPost(() =>
        {
            var damageSpecifier = new DamageSpecifier();
            foreach (var (type, amount) in damage)
                damageSpecifier.DamageDict[type] = amount;

            SEntMan.System<DamageableSystem>().SetDamage(STarget!.Value, damageSpecifier);
        });
        await RunTicks(2);
    }

    private FixedPoint2 DamageOf(ProtoId<DamageTypePrototype> type)
    {
        var patientUid = STarget!.Value;
        var damage = SEntMan.System<DamageableSystem>().GetPositiveDamage((patientUid, SEntMan.GetComponent<DamageableComponent>(patientUid)));
        return damage.DamageDict.TryGetValue(type, out var value) ? value : FixedPoint2.Zero;
    }

    /// <summary>
    ///     Waits for tending to stop, up to far longer than it should take, rather than forever.
    /// </summary>
    private async Task AwaitTending()
    {
        var component = TendingComponent;
        var steps = (float)(SeveralSteps / component.Entries[0].Amount);
        var slowestMultiplier = component.Entries.SelectMany(entry => entry.Substitutes.Values).DefaultIfEmpty(1f).Max();
        var maxSeconds = component.Delay.TotalSeconds * slowestMultiplier * steps + TendingSecondsMargin;
        var ticksPerSecond = (int)STiming.TickRate;
        for (var tick = 0; tick < maxSeconds * ticksPerSecond && ActiveDoAfters.Any(); tick += 10)
            await RunTicks(10);

        Assert.That(ActiveDoAfters.Count(), Is.Zero, $"tending should have stopped by now; damage left: {DamageOf(_blunt)} blunt, {DamageOf(_poison)} poison");
        await RunTicks(2);
    }

    private async Task SpawnOpenPatient()
    {
        await SpawnTarget(PatientProto);
        await SetNode(OpenNode);
    }

    [Test]
    public async Task ClosedWoundIsNotTended()
    {
        await SpawnTarget(PatientProto);
        await Damage((_blunt, SeveralSteps));

        await InteractUsing(ClampProto, awaitDoAfters: false);

        Assert.Multiple(() =>
        {
            Assert.That(TendingComponent.Enabled, Is.False);
            Assert.That(ActiveDoAfters.Count(), Is.Zero, "a closed wound shouldn't start tending");
            Assert.That(DamageOf(_blunt), Is.EqualTo(SeveralSteps));
        });
    }

    /// <summary>
    ///     The server mirrors the construction node into the networked flag, and the client's own check agrees, so it
    ///         can predict tending.
    /// </summary>
    [Test]
    public async Task NodeChangesReachTheClient()
    {
        await SpawnTarget(PatientProto);
        await Damage((_blunt, SeveralSteps));
        var toolNetEntity = await PlaceInHands(ClampProto);
        var clientTendingSystem = CEntMan.System<KsWoundTendingSystem>();

        bool ClientCanTend()
        {
            var patientUid = CTarget!.Value;
            var patient = new Entity<KsWoundTendingComponent>(patientUid, CEntMan.GetComponent<KsWoundTendingComponent>(patientUid));
            return clientTendingSystem.TryGetStep(patient, ToClient(toolNetEntity), out _);
        }

        await Client.WaitAssertion(() => Assert.That(ClientCanTend(), Is.False, "closed"));

        await SetNode(OpenNode);
        Assert.That(TendingComponent.Enabled, Is.True);
        await Client.WaitAssertion(() =>
        {
            var patientUid = CTarget!.Value;
            Assert.That(ClientCanTend(), Is.True,
                $"the client should see the wound open (enabled {CEntMan.GetComponent<KsWoundTendingComponent>(patientUid).Enabled}, " +
                $"damage {CEntMan.System<DamageableSystem>().GetPositiveDamage((patientUid, CEntMan.GetComponent<DamageableComponent>(patientUid))).GetTotal()}, " +
                $"tool {CEntMan.ToPrettyString(ToClient(toolNetEntity))})");
        });

        await SetNode(ClosedNode);
        Assert.That(TendingComponent.Enabled, Is.False);
        await Client.WaitAssertion(() => Assert.That(ClientCanTend(), Is.False, "the client should see the wound closed"));
    }

    /// <summary>
    ///     One use heals more than one step's worth, down to nothing.
    /// </summary>
    [Test]
    public async Task OneUseRepeatsUntilHealed()
    {
        await SpawnOpenPatient();
        await Damage((_blunt, SeveralSteps));

        await InteractUsing(ClampProto, awaitDoAfters: false);
        await AwaitTending();

        Assert.Multiple(() =>
        {
            Assert.That(DamageOf(_blunt), Is.EqualTo(FixedPoint2.Zero), "tending should keep going until it's healed");
            Assert.That(ActiveDoAfters.Count(), Is.Zero);
        });
    }

    /// <summary>
    ///     Closing the wound mid-step stops that step from healing, not only the next one.
    /// </summary>
    [Test]
    public async Task ClosingMidStepHealsNothing()
    {
        await SpawnOpenPatient();
        await Damage((_blunt, SeveralSteps));

        await InteractUsing(ClampProto, awaitDoAfters: false);
        Assert.That(ActiveDoAfters.Count(), Is.EqualTo(1));

        await SetNode(ClosedNode);
        await RunSeconds((float)TendingComponent.Delay.TotalSeconds * 3);

        Assert.That(DamageOf(_blunt), Is.EqualTo(SeveralSteps), "a step finishing after the wound closed shouldn't heal");
    }

    /// <summary>
    ///     Toxin tending needs its own quality, and heals Poison, not Radiation.
    /// </summary>
    [Test]
    public async Task OnlyDetoxificationTendsPoison()
    {
        await SpawnOpenPatient();
        var poison = SeveralSteps;
        var radiation = SeveralSteps;
        await Damage((_poison, poison), (_radiation, radiation));

        await InteractUsing(ClampProto, awaitDoAfters: false);
        await AwaitTending();
        Assert.That(DamageOf(_poison), Is.EqualTo(poison), "a clamping-only tool shouldn't tend poison");

        await InteractUsing(DetoxClampProto, awaitDoAfters: false);
        await AwaitTending();
        Assert.Multiple(() =>
        {
            Assert.That(DamageOf(_poison), Is.EqualTo(FixedPoint2.Zero), "detoxification should tend poison away");
            Assert.That(DamageOf(_radiation), Is.EqualTo(radiation), "radiation isn't tended");
        });
    }

    /// <summary>
    ///     A tool that only stands in for a hemostat keeps doing what it's made for when used on the patient, and
    ///         tends through the verb, slower.
    /// </summary>
    [Test]
    public async Task SubstituteToolTendsThroughTheVerbAndStillCuts()
    {
        await SpawnOpenPatient();
        await Damage((_blunt, SeveralSteps));

        // Used on the patient: construction's cutting edge, not tending.
        await InteractUsing(CuttersProto);
        Assert.Multiple(() =>
        {
            Assert.That(SEntMan.GetComponent<ConstructionComponent>(STarget!.Value).Node, Is.EqualTo(AmputatedNode),
                "using the cutters on the patient should still cut");
            Assert.That(DamageOf(_blunt), Is.EqualTo(SeveralSteps));
        });

        await SetNode(OpenNode);

        // The verb, run from the client as a player would: the client builds it from networked state alone.
        var verbText = string.Empty;
        await Client.WaitPost(() =>
        {
            var clientVerbSystem = CEntMan.System<Client.Verbs.VerbSystem>();
            var verb = clientVerbSystem.GetLocalVerbs(CTarget!.Value, CPlayer, typeof(InteractionVerb))
                .Single(verb => verb.Text == Client.ResolveDependency<ILocalizationManager>().GetString("ks-wound-tending-verb"));
            verbText = verb.Text;
            clientVerbSystem.ExecuteVerb(CTarget!.Value, verb);
        });
        Assert.That(verbText, Is.Not.Empty);
        await RunTicks(2);

        var doAfter = ActiveDoAfters.Single();
        var entry = TendingComponent.Entries[0];
        Assert.That(doAfter.Args.Delay, Is.EqualTo(TendingComponent.Delay * entry.Substitutes.Values.Single()),
            "a substitute takes its multiplier longer");

        await AwaitTending();
        Assert.That(DamageOf(_blunt), Is.EqualTo(FixedPoint2.Zero), "the verb should tend until healed");
    }

    /// <summary>
    ///     Tending picked from the surgery menu with nothing in hand is chosen, as a surgery step is: examining shows
    ///         the tool it takes, and then a stand-in used on the patient tends rather than cuts.
    /// </summary>
    [Test]
    public async Task PickedTendingShowsItsToolAndTakesAStandIn()
    {
        await SpawnOpenPatient();
        await Damage((_blunt, SeveralSteps));

        await Server.WaitAssertion(() =>
        {
            var ev = new KsConstructionEdgeMenuExtraSelectedEvent(SPlayer, "tend:0");
            SEntMan.EventBus.RaiseLocalEvent(STarget!.Value, ref ev);

            var examine = SEntMan.System<ExamineSystemShared>().GetExamineText(STarget.Value, SPlayer).ToMarkup();
            Assert.That(examine, Does.Contain("kstoolstep=\"Clamping\""), "examining should show the tool the picked tending takes");
        });

        await InteractUsing(CuttersProto, awaitDoAfters: false);
        await AwaitTending();
        Assert.Multiple(() =>
        {
            Assert.That(SEntMan.GetComponent<ConstructionComponent>(STarget!.Value).Node, Is.EqualTo(OpenNode),
                "with tending picked, the cutters should tend, not cut");
            Assert.That(DamageOf(_blunt), Is.LessThan(SeveralSteps));
        });
    }
}
