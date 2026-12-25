using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Flood.Forms;
using Content.Server._KS14.Flood.Overseer;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Overseer;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// What the hive knows is only sent to the Flood and to ghosts, so that a modified client cannot show it to crew.
/// </summary>
[TestFixture]
[TestOf(typeof(KsFloodVisibilitySystem))]
public sealed class KsFloodExposureTest : GameTest
{
    // Dirty, so that each case gets a new session: PVS keeps what it last sent to one while it is switched off, and
    // asserts on the entities deleted since when it is switched on again.
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string Human = "MobHuman";
    private const string Form = "KsFloodConstructor";
    private const string Scout = "KsFloodScout";
    private const string Ghost = "MobObserver";

    private static readonly EntProtoId Overseer = "KsFloodOverseer";
    private static readonly EntProtoId View = "KsFloodView";
    private static readonly EntProtoId ScoutView = "KsFloodScout";
    private static readonly EntProtoId RallyMarker = "KsFloodRallyMarker";
    private static readonly EntProtoId AttackMarker = "KsFloodAttackMarker";
    private static readonly EntProtoId Body = "KsFloodCombat";

    // Only exist in the test prototypes below.
    private readonly EntProtoId _growth = "KsTestFloodExposureGrowth";
    private readonly EntProtoId _control = "KsTestFloodExposureControl";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestFloodExposureControl

# Gives birth long after any case is over, so its countdown is running throughout.
- type: entity
  parent: KsFloodGrowth
  id: KsTestFloodExposureGrowth
  components:
  - type: KsFloodGrowth
    spawnInterval: 600
    warningTime: 10
";

    private EntityCoordinates _center;

    private async Task SetUpViewer(string prototype)
    {
        await OverrideCVar(Side.Server, CVars.NetPVS, true);
        _center = (await Pair.CreateTestMap()).GridCoords;
        await AttachTo(prototype);
    }

    private async Task<EntityUid> AttachTo(string prototype)
    {
        EntityUid viewerUid = default;
        await Server.WaitPost(() =>
        {
            viewerUid = SEntMan.SpawnAtPosition(prototype, _center);
            Server.PlayerMan.SetAttachedEntity(ServerSession, viewerUid);
        });
        await Pair.RunTicksSync(10);
        return viewerUid;
    }

    private async Task AssertHiddenEntitiesSent(bool sent)
    {
        NetEntity control = default;
        var hidden = new Dictionary<EntProtoId, NetEntity>();
        await Server.WaitPost(() =>
        {
            control = SEntMan.GetNetEntity(SSpawnAtPosition(_control, _center));
            foreach (var prototype in new[] { View, ScoutView, RallyMarker, AttackMarker })
                hidden[prototype] = SEntMan.GetNetEntity(SSpawnAtPosition(prototype, _center));
        });
        await Pair.RunTicksSync(10);

        // One that had already gone would pass for one that was never sent.
        await Server.WaitAssertion(() =>
        {
            foreach (var (prototype, netEntity) in hidden)
                Assert.That(SEntMan.EntityExists(SEntMan.GetEntity(netEntity)), Is.True, $"precondition: {prototype} is still there");
        });

        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.TryGetEntity(control, out _), Is.True, "precondition: the viewer is sent ordinary entities here");
            using (Assert.EnterMultipleScope())
            {
                foreach (var (prototype, netEntity) in hidden)
                    Assert.That(CEntMan.TryGetEntity(netEntity, out _), Is.EqualTo(sent), $"whether {prototype} was sent");
            }
        });
    }

    [Test]
    [TestCase(Human, false)]
    [TestCase(Form, true)]
    [TestCase(Scout, true)]
    [TestCase(Ghost, true)]
    public async Task ViewsAndMarkersAreSentOnlyToTheFloodAndGhosts(string viewer, bool sent)
    {
        await SetUpViewer(viewer);
        await AssertHiddenEntitiesSent(sent);
    }

    [Test]
    [TestCase(Human, false)]
    [TestCase(Form, true)]
    public async Task ViewCarriedByAnOverseerIsHiddenToo(string viewer, bool sent)
    {
        await SetUpViewer(viewer);
        NetEntity overseer = default;
        NetEntity view = default;
        await Server.WaitPost(() =>
        {
            var overseerUid = SSpawnAtPosition(Overseer, _center);
            overseer = SEntMan.GetNetEntity(overseerUid);
            view = SEntMan.GetNetEntity(SComp<KsFloodOverseerComponent>(overseerUid).View!.Value);
        });
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.TryGetEntity(overseer, out _), Is.True, "precondition: the viewer is sent the overseer");
            Assert.That(CEntMan.TryGetEntity(view, out _), Is.EqualTo(sent));
        });
    }

    [Test]
    public async Task LeavingTheFloodHidesNewViewsAndMarkers()
    {
        await SetUpViewer(Human);
        var formUid = await AttachTo(Form);
        await Server.WaitPost(() => SEntMan.RemoveComponent<KsFloodFormComponent>(formUid));
        await Pair.RunTicksSync(5);
        await AssertHiddenEntitiesSent(false);
    }

    [Test]
    [TestCase(Form)]
    [TestCase(Ghost)]
    public async Task CountdownIsSentOnceThePlayerMaySeeIt(string viewer)
    {
        await SetUpViewer(Human);
        EntityUid growthUid = default;
        await Server.WaitPost(() => growthUid = SSpawnAtPosition(_growth, _center));
        await Pair.RunTicksSync(10);

        var growthNetEntity = SEntMan.GetNetEntity(growthUid);
        TimeSpan GetSentDeadline()
            => CEntMan.GetComponent<KsFloodGrowthComponent>(CEntMan.GetEntity(growthNetEntity)).NextSpawn;

        var spentNetEntity = await SpawnSpentBody();
        bool WasSentSpent()
            => CEntMan.HasComponent<KsFloodSpentComponent>(CEntMan.GetEntity(spentNetEntity));

        await Client.WaitAssertion(() =>
        {
            Assert.That(GetSentDeadline(), Is.EqualTo(TimeSpan.Zero), "crew were sent the countdown");
            Assert.That(WasSentSpent(), Is.False, "crew were told that the body is spent");
        });

        await AttachTo(viewer);
        var deadline = SComp<KsFloodGrowthComponent>(growthUid).NextSpawn;
        Assert.That(deadline, Is.GreaterThan(TimeSpan.Zero), "precondition: the growth has a deadline");
        await Client.WaitAssertion(() =>
        {
            Assert.That(GetSentDeadline(), Is.EqualTo(deadline), "the countdown was not sent after the player changed bodies");
            Assert.That(WasSentSpent(), Is.True, "the spent marker was not sent after the player changed bodies");
        });
    }

    [Test]
    public async Task HiveInfoIsSentWhenThePlayersBodyBecomesAForm()
    {
        await SetUpViewer(Human);
        var spentNetEntity = await SpawnSpentBody();
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.HasComponent<KsFloodSpentComponent>(CEntMan.GetEntity(spentNetEntity)), Is.False,
                "crew were told that the body is spent"));

        await Server.WaitPost(() => SEntMan.EnsureComponent<KsFloodFormComponent>(ServerSession.AttachedEntity!.Value));
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.HasComponent<KsFloodSpentComponent>(CEntMan.GetEntity(spentNetEntity)), Is.True));
    }

    private async Task<NetEntity> SpawnSpentBody()
    {
        NetEntity netEntity = default;
        await Server.WaitPost(() =>
        {
            var bodyUid = SSpawnAtPosition(Body, _center);
            SEntMan.System<KsFloodFormSystem>().SetReanimated((bodyUid, SComp<KsFloodFormComponent>(bodyUid)), true);
            netEntity = SEntMan.GetNetEntity(bodyUid);
        });
        await Pair.RunTicksSync(10);
        return netEntity;
    }
}
