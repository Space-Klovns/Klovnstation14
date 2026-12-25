using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Flood.Hive;
using Content.Server._KS14.Flood.Infection;
using Content.Server._KS14.Flood.Swarm;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Hive;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared._KS14.Flood.Swarm;
using Content.Shared.Examine;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Client.GameObjects;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

public abstract class KsFloodClientInfoTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    protected const string Human = "MobHuman";
    protected const string Form = "KsFloodConstructor";

    protected EntityCoordinates Center;

    protected async Task SetUpMap()
        => Center = (await Pair.CreateTestMap()).GridCoords;

    /// <summary>
    /// Leaves the hive room for more forms, so that the cap holds no growth.
    /// </summary>
    protected async Task PinPopulationCap()
    {
#pragma warning disable RA0002
        await Server.WaitPost(() => SEntMan.System<KsFloodHiveSystem>().EnsureHive().Comp.PopulationCap = 30);
#pragma warning restore RA0002
    }

    protected async Task<EntityUid> SpawnAtCenter(string prototype)
    {
        EntityUid uid = default;
        await Server.WaitPost(() => uid = SEntMan.SpawnAtPosition(prototype, Center));
        await Pair.RunTicksSync(10);
        return uid;
    }

    protected async Task<EntityUid> AttachTo(string prototype)
    {
        var uid = await SpawnAtCenter(prototype);
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession, uid));
        await Pair.RunTicksSync(10);
        return uid;
    }

    protected EntityUid ClientUid(EntityUid serverUid)
        => CEntMan.GetEntity(SEntMan.GetNetEntity(serverUid));

    protected string Localize(string id, params (string, object)[] arguments)
        => Client.ResolveDependency<ILocalizationManager>().GetString(id, arguments);

    /// <summary>
    /// What the client says on examining, whatever the server would answer.
    /// </summary>
    protected string Examine(EntityUid serverUid)
        => CEntMan.System<ExamineSystemShared>()
            .GetExamineText(ClientUid(serverUid), Client.ResolveDependency<Robust.Client.Player.IPlayerManager>().LocalEntity)
            .ToMarkup();
}

[TestOf(typeof(KsSharedFloodInfectorSystem))]
public sealed class KsFloodClientExamineTest : KsFloodClientInfoTest
{
    // Nothing may hold the growth or release a carrier of its own accord while a test looks at it.
    private const string Growth = "KsTestFloodExaminedGrowth";

    [TestPrototypes]
    private const string Prototypes = @$"
- type: entity
  parent: KsFloodGrowth
  id: {Growth}
  components:
  - type: Sprite
    scale: 1,1
    color: ""#FFFFFFFF""
  - type: KsFloodGrowth
    spawnInterval: 600
    warningTime: 1
    maxOffspring: 100
    crowdLimit: 100
    carpetLaying:
      interval: 600
      tiles: 1
      limit: 1
      range: 1
";

    private const string Infector = "KsTestFloodExaminedInfector";

    // No bite or conversion comes due while the test examines.
    [TestPrototypes]
    private const string InfectorPrototypes = @$"
- type: entity
  parent: KsFloodInfector
  id: {Infector}
  components:
  - type: KsFloodInfector
    latchRange: 1
    biteInterval: 600
    conversionTime: 600
    biteDamage:
      types:
        Piercing: 1
  - type: KsFloodSwarm
    maxMembers: 6
    mergeRange: 1
    mergeInterval: 600
";

    [Test]
    [TestCase(Form)]
    [TestCase("MobObserver")]
    public async Task GrowthCountdownIsExaminedOnlyByThoseWhoMayKnow(string viewer)
    {
        await SetUpMap();
        await PinPopulationCap();
        await AttachTo(viewer);
        var growthUid = await SpawnAtCenter(Growth);

        string expected = default!;
        await Client.WaitAssertion(() =>
        {
            var growthSystem = CEntMan.System<Content.Client._KS14.Flood.Biomass.KsFloodGrowthSystem>();
            var clientUid = ClientUid(growthUid);
            expected = Localize("ks-flood-countdown",
                ("seconds", growthSystem.GetSecondsLeft((clientUid, CEntMan.GetComponent<KsFloodGrowthComponent>(clientUid)))));
            Assert.That(Examine(growthUid), Does.Contain(expected));
        });

        // A client keeps what it was sent, so the check is what stops it telling a player who is crew again.
        await AttachTo(Human);
        await Client.WaitAssertion(() =>
        {
            var clientUid = ClientUid(growthUid);
            var growthComponent = CEntMan.GetComponent<KsFloodGrowthComponent>(clientUid);
            Assert.That(growthComponent.NextSpawn, Is.Not.EqualTo(TimeSpan.Zero), "precondition: the client has the deadline");
            var countdown = Localize("ks-flood-countdown",
                ("seconds", CEntMan.System<Content.Client._KS14.Flood.Biomass.KsFloodGrowthSystem>()
                    .GetSecondsLeft((clientUid, growthComponent))));
            Assert.That(Examine(growthUid), Does.Not.Contain(countdown));
        });
    }

    [Test]
    public async Task ThirdPartyExaminesALatchedInfectorAndItsHost()
    {
        await SetUpMap();
        await AttachTo(Human);
        EntityUid hostUid = default;
        EntityUid infectorUid = default;
        await Server.WaitPost(() =>
        {
            hostUid = SEntMan.SpawnAtPosition(Human, Center);
            infectorUid = SEntMan.SpawnAtPosition(Infector, Center);
            var infectorComponent = SEntMan.GetComponent<KsFloodInfectorComponent>(infectorUid);
            Assert.That(SEntMan.System<KsFloodInfectorSystem>().TryLatch((infectorUid, infectorComponent), hostUid));
        });
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() =>
        {
            Assert.That(Examine(infectorUid), Does.Contain(Localize("ks-flood-examine-feeding")));
            Assert.That(Examine(hostUid), Does.Contain(Localize("ks-flood-examine-host-living")));
        });

        await Server.WaitPost(() => SEntMan.System<MobStateSystem>().ChangeMobState(hostUid, MobState.Dead));
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() =>
        {
            Assert.That(Examine(infectorUid), Does.Contain(Localize("ks-flood-examine-converting")));
            Assert.That(Examine(hostUid), Does.Contain(Localize("ks-flood-examine-host-dead")));
        });
    }

    [Test]
    public async Task SwarmCountFollowsMergesAndLosses()
    {
        await SetUpMap();
        // A ghost, as a lone infector goes for living crew instead of waiting to merge.
        await AttachTo("MobObserver");
        var swarmUid = await SpawnAtCenter(Infector);

        async Task AssertCount(int count)
        {
            await Pair.RunTicksSync(5);
            await Client.WaitAssertion(() =>
                Assert.That(Examine(swarmUid), Does.Contain(Localize("ks-flood-swarm-count", ("count", count)))));
        }

        await Server.WaitPost(() =>
        {
            var otherUid = SEntMan.SpawnAtPosition(Infector, Center);
#pragma warning disable RA0002 // Skip the wait before merging.
            SEntMan.GetComponent<KsFloodSwarmComponent>(swarmUid).NextMerge = TimeSpan.Zero;
            SEntMan.GetComponent<KsFloodSwarmComponent>(otherUid).NextMerge = TimeSpan.Zero;
#pragma warning restore RA0002
            Assert.That(SEntMan.System<KsFloodSwarmSystem>().TryMerge(swarmUid), "precondition: they merged");
        });
        await AssertCount(2);

        await Server.WaitPost(() =>
        {
            var otherUid = SEntMan.SpawnAtPosition(Infector, Center);
#pragma warning disable RA0002
            SEntMan.GetComponent<KsFloodSwarmComponent>(swarmUid).NextMerge = TimeSpan.Zero;
            SEntMan.GetComponent<KsFloodSwarmComponent>(otherUid).NextMerge = TimeSpan.Zero;
#pragma warning restore RA0002
            Assert.That(SEntMan.System<KsFloodSwarmSystem>().TryMerge(swarmUid), "precondition: they merged again");
        });
        await AssertCount(3);

        await Server.WaitPost(() => Assert.That(SEntMan.System<KsFloodSwarmSystem>().TrySpendMember(swarmUid)));
        await AssertCount(2);
    }

    [Test]
    public async Task SpentBodySaysSoToTheFlood()
    {
        await SetUpMap();
        await AttachTo(Form);
        var bodyUid = await SpawnAtCenter("KsFloodCombat");
        await Server.WaitPost(() => SEntMan.System<Content.Server._KS14.Flood.Forms.KsFloodFormSystem>()
            .SetReanimated((bodyUid, SEntMan.GetComponent<KsFloodFormComponent>(bodyUid)), true));
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() => Assert.That(Examine(bodyUid), Does.Contain(Localize("ks-flood-spent"))));
    }
}

[TestOf(typeof(Content.Client._KS14.Flood.Biomass.KsFloodGrowthSystem))]
public sealed class KsFloodGrowthSwellTest : KsFloodClientInfoTest
{
    // Nothing may hold the growth or release a carrier of its own accord while a test looks at it.
    private const string Growth = "KsTestFloodSwellingGrowth";

    [TestPrototypes]
    private const string Prototypes = @$"
- type: entity
  parent: KsFloodGrowth
  id: {Growth}
  components:
  - type: Sprite
    scale: 1,1
    color: ""#FFFFFFFF""
  - type: KsFloodGrowth
    spawnInterval: 600
    warningTime: 1
    maxOffspring: 100
    crowdLimit: 100
    carpetLaying:
      interval: 600
      tiles: 1
      limit: 1
      range: 1
";

    [Test]
    public async Task GrowthSwellsTowardsItsCarrierForTheFloodOnly()
    {
        await SetUpMap();
        await PinPopulationCap();
        await AttachTo(Form);
        var growthUid = await SpawnAtCenter(Growth);

        SpriteComponent Sprite() => CEntMan.GetComponent<SpriteComponent>(ClientUid(growthUid));
        var original = (await GetPrototypeSprite()).Item1;
        var originalColor = (await GetPrototypeSprite()).Item2;

        async Task SetRemaining(float fraction)
        {
            await Server.WaitPost(() =>
            {
                var growthComponent = SEntMan.GetComponent<KsFloodGrowthComponent>(growthUid);
#pragma warning disable RA0002
                growthComponent.NextSpawn = Server.Timing.CurTime + growthComponent.SpawnInterval * fraction;
#pragma warning restore RA0002
                SEntMan.Dirty(growthUid, growthComponent);
            });
            await Pair.RunTicksSync(10);
        }

        await SetRemaining(1f);
        await Client.WaitAssertion(() => Assert.That(Sprite().Scale.X, Is.LessThan(original), "not small after a carrier"));
        await SetRemaining(0.01f);
        await Client.WaitAssertion(() => Assert.That(Sprite().Scale.X, Is.GreaterThan(original), "not swollen before the next"));

        await Server.WaitPost(() =>
        {
#pragma warning disable RA0002
            SEntMan.GetComponent<KsFloodGrowthComponent>(growthUid).MaxOffspring = 0;
#pragma warning restore RA0002
        });
        await Pair.RunSeconds(3);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.GetComponent<KsFloodGrowthComponent>(ClientUid(growthUid)).Hold,
                Is.Not.EqualTo(KsFloodSpawnHold.None), "precondition: the growth is held");
            Assert.That(Sprite().Color.R, Is.LessThan(originalColor.R), "not dulled while held");
        });

        await AttachTo(Human);
        await Client.WaitAssertion(() =>
        {
            Assert.That(Sprite().Scale.X, Is.EqualTo(original), "crew see it swollen");
            Assert.That(Sprite().Color, Is.EqualTo(originalColor), "crew see it dulled");
        });
    }

    private async Task<(float, Color)> GetPrototypeSprite()
    {
        var result = (0f, Color.White);
        await Client.WaitPost(() =>
        {
            var uid = CEntMan.SpawnEntity(Growth, MapCoordinates.Nullspace);
            var spriteComponent = CEntMan.GetComponent<SpriteComponent>(uid);
            result = (spriteComponent.Scale.X, spriteComponent.Color);
            CEntMan.DeleteEntity(uid);
        });
        return result;
    }
}

[TestOf(typeof(KsSharedFloodHiveStatusSystem))]
public sealed class KsFloodHiveStatusTest : KsFloodClientInfoTest
{
    private async Task Census()
    {
        await Server.WaitPost(() => SEntMan.System<KsFloodHiveSystem>().RequestCensus());
        await Pair.RunTicksSync(10);
    }

    [Test]
    [TestCase(Human)]
    [TestCase(Form)]
    public async Task StatusReachesOnlyItsOwnPlayer(string viewer)
    {
        await OverrideCVar(Side.Server, CVars.NetPVS, true);
        await SetUpMap();
        var viewerUid = await AttachTo(viewer);
        var memberUid = await SpawnAtCenter(Form);
        var session = await Server.AddDummySession();
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(session, memberUid));
        await Pair.RunTicksSync(5);
        await Census();

        await Server.WaitAssertion(() => Assert.That(
            SEntMan.GetComponent<KsFloodHiveStatusComponent>(memberUid).Report, Is.Not.Null, "precondition: the member was told"));
        await Client.WaitAssertion(() =>
        {
            if (viewer == Form)
            {
                Assert.That(CEntMan.GetComponent<KsFloodHiveStatusComponent>(ClientUid(viewerUid)).Report, Is.Not.Null,
                    "control: a member is told on its own client");
            }

            Assert.That(CEntMan.EntityExists(ClientUid(memberUid)), "control: the other member is sent");
            // A client drops a networked component that it is not sent.
            Assert.That(CEntMan.GetComponentOrNull<KsFloodHiveStatusComponent>(ClientUid(memberUid))?.Report, Is.Null,
                "another player's client was told");
        });
    }

    [Test]
    public async Task NewBodyKnowsAsSoonAsItsPlayerAttaches()
    {
        await SetUpMap();
        await AttachTo(Form);
        await Census();
        var bodyUid = await SpawnAtCenter(Form);

        await Server.WaitAssertion(() =>
        {
            var statusComponent = SEntMan.GetComponent<KsFloodHiveStatusComponent>(bodyUid);
            Assert.That(statusComponent.Report, Is.Null, "precondition: nobody has had the body");
            Server.PlayerMan.SetAttachedEntity(ServerSession, bodyUid);
            Assert.That(statusComponent.Report, Is.Not.Null);
        });
    }

    [Test]
    public async Task AutonomousFormEvolvesOnceTheHiveIsAtTheStage()
    {
        await SetUpMap();
        var formUid = await SpawnAtCenter("KsFloodCombat");
        await Server.WaitAssertion(() =>
        {
            SEntMan.SpawnAtPosition("KsFloodCarpet", Center);
#pragma warning disable RA0002
            SEntMan.System<KsFloodHiveSystem>().EnsureHive().Comp.Stage = 1;
#pragma warning restore RA0002
            var ev = new KsFloodEvolveActionEvent { Performer = formUid, Prototype = "KsFloodStalker", MinimumStage = 1 };
            SEntMan.EventBus.RaiseLocalEvent(formUid, (object)ev);
            Assert.That(ev.Handled, Is.True);
        });
    }
}
