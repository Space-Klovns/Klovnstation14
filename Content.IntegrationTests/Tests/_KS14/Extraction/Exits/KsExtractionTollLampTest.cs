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
using Robust.Shared.Maths;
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

    private readonly EntProtoId LiveGatePrototype = "KsRaidExtractionTollGate";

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

        // Floor out to the far contractors: one standing off the gate's grid would not meet its sensor at any radius.
        await Server.WaitPost(() =>
        {
            var mapSystem = Server.System<SharedMapSystem>();
            for (var x = 0; x <= (int) MathF.Ceiling(Far) + 1; x++)
            {
                mapSystem.SetTile(testMap.Grid, new Vector2i(x, 0), testMap.Tile.Tile);
            }
        });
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

    private float Near => _radius * 0.8f;
    private float Far => _radius + 1f;

    /// <summary>
    ///     The lamp counts the living contractors in its radius: green when all of them can pay, blue when some can, amber
    ///         when none can or nobody is there. No two steps in a row expect the same colour, so a lamp that missed a
    ///         change shows.
    /// </summary>
    [Test]
    public async Task TheLampShowsWhoNearbyCanPay()
    {
        await SetUpGate();
        await SpawnContractor(Price() * 2, Far);
        await AssertLamp(KsExtractionTollLampState.Amber, "nobody is near, only a contractor out of the radius who can pay");

        var justEnoughUid = await SpawnContractor(Price(), Near);
        var plentyUid = await SpawnContractor(Price() * 2, Near);
        await AssertLamp(KsExtractionTollLampState.Green, "both contractors near can pay");

        var shortUid = await SpawnContractor(Price() - 1, Near);
        var brokeUid = await SpawnContractor(0, Near);
        await AssertLamp(KsExtractionTollLampState.Blue, "two near can pay and two can't");

        await Server.WaitPost(() =>
        {
            Server.System<MobStateSystem>().ChangeMobState(shortUid, MobState.Dead);
            Server.System<MobStateSystem>().ChangeMobState(brokeUid, MobState.Dead);
        });
        await Pair.RunTicksSync(5);
        await AssertLamp(KsExtractionTollLampState.Green, "the two who can't pay are dead, and the dead don't count");

        await SpawnContractor(Price() - 1, Near);
        await AssertLamp(KsExtractionTollLampState.Blue, "another who can't pay came");

        await Server.WaitPost(() =>
        {
            SEntMan.DeleteEntity(justEnoughUid);
            SEntMan.DeleteEntity(plentyUid);
        });
        await Pair.RunTicksSync(5);
        await AssertLamp(KsExtractionTollLampState.Amber, "the two who could pay were deleted, and only one who can't is left near");
    }

    private async Task AssertLamp(KsExtractionTollLampState expected, string situation)
    {
        await Server.WaitAssertion(() => Assert.That(LampWithLight(), Is.EqualTo(expected), situation));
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
    ///     The live gate has the lamp, and it starts amber.
    /// </summary>
    [Test]
    public async Task TheLiveGateHasALampThatStartsAmber()
    {
        if (!SProtoMan.HasIndex(LiveGatePrototype))
            Assert.Ignore($"{LiveGatePrototype} is module data and the module is not here.");

        await SetUpGate(LiveGatePrototype);

        await Server.WaitAssertion(() =>
        {
            Assert.That(LampWithLight(), Is.EqualTo(KsExtractionTollLampState.Amber));
        });
    }
}
