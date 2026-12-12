#nullable enable
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Exits;
using Content.Server._KS14.Extraction.Scoring;
using Content.Shared._KS14.Extraction.Exits;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using NUnit.Framework;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Exits;

/// <summary>
///     A toll gate's lamp: blue when some of the contractors near it can pay, green when all can, amber otherwise. Mechanism
///         tests on a test gate and mobs with a body, and the live gate checked as content.
/// </summary>
[TestFixture]
[TestOf(typeof(KsExtractionTollLampSystem))]
public sealed class KsExtractionTollLampTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsTestRaidBeacon
  id: KsTestRaidTollLampGate
  components:
  - type: Appearance
  - type: PointLight
  - type: KsExtractionToll
    price: 20
  - type: KsExtractionTollLamp
    radius: 3
    colors:
      Amber: ""#ffb347""
      Blue: ""#4fb3ff""
      Green: ""#4cff6b""

- type: entity
  parent: KsTestRaidMob
  id: KsTestRaidTollLampMob
  components:
  - type: Physics
    bodyType: Dynamic
    fixedRotation: true
  - type: Fixtures
    fixtures:
      body:
        shape:
          !type:PhysShapeCircle
          radius: 0.2
        density: 10
        layer:
        - MobLayer

- type: entity
  parent: KsTestExtractionRuleLong
  id: KsTestExtractionRuleTollLamp
  components:
  - type: KsRaidLedger
    startingScrip: 30
";

    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _rule = "KsTestExtractionRuleTollLamp";
    private readonly EntProtoId _mob = "KsTestRaidTollLampMob";
    private readonly EntProtoId _gate = "KsTestRaidTollLampGate";

    private static readonly EntProtoId LiveGatePrototype = "KsRaidExtractionTollGate";

    private EntityUid _gateUid;
    private EntityCoordinates _gateCoordinates;
    private float _radius;

    private async Task SetUpGate(EntProtoId? gatePrototype = null)
    {
        var testMap = await Pair.CreateTestMap();
        _gateCoordinates = testMap.GridCoords;
        _ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await Server.WaitPost(() => _gateUid = SEntMan.SpawnAtPosition(gatePrototype ?? _gate, _gateCoordinates));
        await Pair.RunTicksSync(5);
        _radius = SEntMan.GetComponent<KsExtractionTollLampComponent>(_gateUid).Radius;
    }

    private EntityUid _ruleUid;

    /// <summary>
    ///     A contractor with the amount of scrip, <paramref name="distance"/> tiles from the gate.
    /// </summary>
    private async Task<EntityUid> SpawnContractor(int scrip, float distance)
    {
        EntityUid mobUid = default;
        await Server.WaitPost(() =>
        {
            mobUid = SEntMan.SpawnAtPosition(_mob, _gateCoordinates.Offset(new Vector2(distance, 0f)));
            Server.System<KsRaidOwnershipSystem>().SetOwner(mobUid, new NetUserId(Guid.NewGuid()));
        });
        await SetScrip(mobUid, scrip);
        await Pair.RunTicksSync(5);
        return mobUid;
    }

    private async Task SetScrip(EntityUid mobUid, int scrip)
    {
        await Server.WaitPost(() =>
        {
            var scoring = Server.System<KsRaidScoringSystem>();
            Assert.That(scoring.TryGetLedger(out var ledger));
            var body = (mobUid, SEntMan.GetComponent<KsRaidBodyComponent>(mobUid));
            var current = scoring.EnsureEntry(ledger, body.Item2.UserId).Scrip;
            scoring.AddScrip(ledger, body, scrip - current);
        });
        await Pair.RunTicksSync(1);
    }

    private async Task MoveTo(EntityUid mobUid, float distance)
    {
        await Server.WaitPost(() =>
        {
            Server.System<SharedTransformSystem>().SetCoordinates(mobUid, _gateCoordinates.Offset(new Vector2(distance, 0f)));

            // A sleeping body keeps its contacts through a teleport; a walking one is awake.
            Server.System<SharedPhysicsSystem>().WakeBody(mobUid);
        });
        await Pair.RunTicksSync(5);
    }

    private KsExtractionTollLampState Lamp()
    {
        Assert.That(Server.System<SharedAppearanceSystem>().TryGetData<KsExtractionTollLampState>(_gateUid, KsExtractionTollLampVisuals.State, out var state));
        return state;
    }

    /// <summary>
    ///     The state of the lamp, having checked the gate's light is the colour the component names for it.
    /// </summary>
    private KsExtractionTollLampState LampWithLight()
    {
        var state = Lamp();
        var colors = SEntMan.GetComponent<KsExtractionTollLampComponent>(_gateUid).Colors;
        Assert.That(colors.TryGetValue(state, out var expected), Is.True, $"a colour for {state}");
        Assert.That(Server.System<SharedPointLightSystem>().TryGetLight(_gateUid, out var light));
        Assert.That(light!.Color, Is.EqualTo(expected), $"the light follows the {state} lamp");
        return state;
    }

    private int Price()
    {
        return SEntMan.GetComponent<KsExtractionTollComponent>(_gateUid).Price;
    }

    private float Near => _radius * 0.3f;
    private float Far => _radius + 4f;

    [Test]
    public async Task NobodyNearbyIsAmber()
    {
        await SetUpGate();
        await SpawnContractor(Price() * 2, Far);

        await Server.WaitAssertion(() => Assert.That(LampWithLight(), Is.EqualTo(KsExtractionTollLampState.Amber)));
    }

    [Test]
    public async Task EveryoneNearbyCanPayIsGreen()
    {
        await SetUpGate();
        await SpawnContractor(Price(), Near);
        await SpawnContractor(Price() * 2, Near);

        await Server.WaitAssertion(() => Assert.That(LampWithLight(), Is.EqualTo(KsExtractionTollLampState.Green)));
    }

    [Test]
    public async Task SomeNearbyCanPayIsBlue()
    {
        await SetUpGate();
        await SpawnContractor(Price(), Near);
        await SpawnContractor(Price() - 1, Near);
        await SpawnContractor(Price() * 2, Far);

        await Server.WaitAssertion(() => Assert.That(LampWithLight(), Is.EqualTo(KsExtractionTollLampState.Blue)));
    }

    [Test]
    public async Task NobodyNearbyCanPayIsAmber()
    {
        await SetUpGate();
        await SpawnContractor(Price() - 1, Near);
        await SpawnContractor(0, Near);

        await Server.WaitAssertion(() => Assert.That(LampWithLight(), Is.EqualTo(KsExtractionTollLampState.Amber)));
    }

    [Test]
    public async Task LeavingTheRadiusAndComingBackUpdatesTheLamp()
    {
        await SetUpGate();
        var richUid = await SpawnContractor(Price(), Near);
        var poorUid = await SpawnContractor(0, Near);
        await Server.WaitAssertion(() => Assert.That(LampWithLight(), Is.EqualTo(KsExtractionTollLampState.Blue)));

        await MoveTo(poorUid, Far);
        await Server.WaitAssertion(() => Assert.That(LampWithLight(), Is.EqualTo(KsExtractionTollLampState.Green), "the one who can't pay left"));

        await MoveTo(richUid, Far);
        await Server.WaitAssertion(() => Assert.That(LampWithLight(), Is.EqualTo(KsExtractionTollLampState.Amber), "nobody is left"));

        await MoveTo(poorUid, Near);
        await Server.WaitAssertion(() => Assert.That(LampWithLight(), Is.EqualTo(KsExtractionTollLampState.Amber), "someone who can't pay came"));
    }

    [Test]
    public async Task AChangeOfScripUpdatesTheLamp()
    {
        await SetUpGate();
        var mobUid = await SpawnContractor(0, Near);
        await Server.WaitAssertion(() => Assert.That(LampWithLight(), Is.EqualTo(KsExtractionTollLampState.Amber)));

        await SetScrip(mobUid, Price());
        await Server.WaitAssertion(() => Assert.That(LampWithLight(), Is.EqualTo(KsExtractionTollLampState.Green), "earned enough"));

        await SpawnContractor(0, Near);
        await Server.WaitAssertion(() => Assert.That(LampWithLight(), Is.EqualTo(KsExtractionTollLampState.Blue)));

        await SetScrip(mobUid, Price() - 1);
        await Server.WaitAssertion(() => Assert.That(LampWithLight(), Is.EqualTo(KsExtractionTollLampState.Amber), "spent below the price"));
    }

    [Test]
    public async Task ADeletedContractorIsForgotten()
    {
        await SetUpGate();
        var richUid = await SpawnContractor(Price(), Near);
        await SpawnContractor(0, Near);
        await Server.WaitAssertion(() => Assert.That(LampWithLight(), Is.EqualTo(KsExtractionTollLampState.Blue)));

        await Server.WaitPost(() => SEntMan.DeleteEntity(richUid));
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() => Assert.That(LampWithLight(), Is.EqualTo(KsExtractionTollLampState.Amber)));
    }

    /// <summary>
    ///     A broke contractor who dies near the gate no longer keeps it from green.
    /// </summary>
    [Test]
    public async Task ADeadContractorIsNotCounted()
    {
        await SetUpGate();
        await SpawnContractor(Price(), Near);
        var brokeUid = await SpawnContractor(0, Near);
        await Server.WaitAssertion(() => Assert.That(LampWithLight(), Is.EqualTo(KsExtractionTollLampState.Blue)));

        await Server.WaitPost(() => Server.System<MobStateSystem>().ChangeMobState(brokeUid, MobState.Dead));
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() => Assert.That(LampWithLight(), Is.EqualTo(KsExtractionTollLampState.Green)));
    }

    /// <summary>
    ///     The price is read-only to VV, so <c>vvwrite</c> lands only through the path the toll registers, through the
    ///         setter, and the lamp follows it.
    /// </summary>
    [Test]
    public async Task AVvWriteOfThePriceUpdatesTheLamp()
    {
        await SetUpGate();
        var price = Price();
        await SpawnContractor(price, Near);
        await Server.WaitAssertion(() => Assert.That(LampWithLight(), Is.EqualTo(KsExtractionTollLampState.Green)));

        var name = nameof(KsExtractionTollComponent).Replace("Component", string.Empty);
        await Server.WaitPost(() => Server.ResolveDependency<IConsoleHost>()
            .ExecuteCommand($"vvwrite /entity/{_gateUid.Id}/{name}/{nameof(KsExtractionTollComponent.Price)} {price + 1}"));
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Price(), Is.EqualTo(price + 1), "the write should land");
            Assert.That(LampWithLight(), Is.EqualTo(KsExtractionTollLampState.Amber), "the lamp should follow the new price");
        });
    }

    /// <summary>
    ///     The live gate has the lamp, with a sensor of the radius it names, and starts amber.
    /// </summary>
    [Test]
    public async Task TheLiveGateHasALampThatStartsAmber()
    {
        await SetUpGate(LiveGatePrototype);

        await Server.WaitAssertion(() =>
        {
            Assert.That(LampWithLight(), Is.EqualTo(KsExtractionTollLampState.Amber));
            var fixturesComponent = SEntMan.GetComponent<FixturesComponent>(_gateUid);
            Assert.That(fixturesComponent.Fixtures.TryGetValue(KsExtractionTollLampComponent.FixtureId, out var fixture), "the lamp's sensor");
            Assert.That(fixture!.Hard, Is.False);
        });
    }
}
