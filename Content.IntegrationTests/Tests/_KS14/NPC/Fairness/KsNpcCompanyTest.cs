#nullable enable
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Fairness;
using Content.Server._KS14.NPC.Perception;
using Content.Shared._KS14.NPC;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC.Fairness;

/// <summary>
///     Company (<see cref="KsNpcCompanySystem"/>): worked out once per <see cref="KsNpcFairnessComponent.CompanyInterval"/>, so
///         a friend walking up or away is noticed once the interval is up and not before; a friend arriving, leaving or going
///         down is noticed at once.
/// </summary>
public sealed class KsNpcCompanyTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    private readonly string _companyMob = "KsCompanyTestMob";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsCompanyTestMob
  components:
  - type: KsNpcFairness
    companyInterval: 2
    draw:
      time: 0
    survive:
      aloneRange: 5
    solo:
      companyRange: 5
";

    /// <summary>
    ///     A friend walking within range is company only once the interval is up, and walking away is alone again only then.
    /// </summary>
    [Test]
    public async Task TestWalkingFriendNoticedAfterTheInterval()
    {
        var (entManager, gridUid) = await SetUp();
        var companySystem = entManager.System<KsNpcCompanySystem>();
        var transformSystem = entManager.System<SharedTransformSystem>();
        var timing = Server.ResolveDependency<IGameTiming>();
        EntityUid mobUid = default;
        EntityUid friendUid = default;
        TimeSpan interval = default;

        await Server.WaitAssertion(() =>
        {
            mobUid = SpawnAt(entManager, _companyMob, gridUid, 0, 0);
            friendUid = SpawnAt(entManager, _companyMob, gridUid, 9, 0);
            interval = entManager.GetComponent<KsNpcFairnessComponent>(mobUid).CompanyInterval;
            Assert.That(companySystem.HasCompanySolo(mobUid), Is.False, "a friend beyond its range is no company");
            Assert.That(companySystem.HasCompanyAlone(mobUid), Is.False, "nor within the alone range");

            transformSystem.SetCoordinates(friendUid, new EntityCoordinates(gridUid, new Vector2(2.5f, 0.5f)));
            Assert.That(companySystem.HasCompanySolo(mobUid), Is.False, "the answer holds for the interval");
        });

        await Pair.RunTicksSync(Ticks(timing, interval) + 1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(companySystem.HasCompanySolo(mobUid), "a friend walked within range is company after the interval");
            Assert.That(companySystem.HasCompanyAlone(mobUid), "for the alone range too");

            transformSystem.SetCoordinates(friendUid, new EntityCoordinates(gridUid, new Vector2(9.5f, 0.5f)));
            Assert.That(companySystem.HasCompanySolo(mobUid), "still company within the interval");
        });

        await Pair.RunTicksSync(Ticks(timing, interval) + 1);
        await Server.WaitAssertion(() =>
            Assert.That(companySystem.HasCompanySolo(mobUid), Is.False, "a friend walked away is no company after the interval"));
    }

    /// <summary>
    ///     A friend spawning near, being deleted, or going down changes the answer on the same tick.
    /// </summary>
    [Test]
    public async Task TestArrivingLeavingAndDownedNoticedAtOnce()
    {
        var (entManager, gridUid) = await SetUp();
        var companySystem = entManager.System<KsNpcCompanySystem>();
        var soloSystem = entManager.System<KsNpcSoloSystem>();

        await Server.WaitAssertion(() =>
        {
            var mobUid = SpawnAt(entManager, _companyMob, gridUid, 0, 0);
            Assert.That(soloSystem.IsSolo(mobUid), "nobody near: solo");

            var friendUid = SpawnAt(entManager, _companyMob, gridUid, 2, 0);
            Assert.That(soloSystem.IsSolo(mobUid), Is.False, "a friend arriving near is company at once");

            entManager.DeleteEntity(friendUid);
            Assert.That(soloSystem.IsSolo(mobUid), "a friend leaving is no company at once");

            var downedUid = SpawnAt(entManager, _companyMob, gridUid, 2, 0);
            Assert.That(companySystem.HasCompanyAlone(mobUid), "a friend near is company");
            entManager.System<MobStateSystem>().ChangeMobState(downedUid, MobState.Dead);
            Assert.That(companySystem.HasCompanyAlone(mobUid), Is.False, "a friend going down is no company at once");
            Assert.That(soloSystem.IsSolo(mobUid), "and it is solo again");
        });
    }

    /// <summary>
    ///     A hostile in sight that is deleted before perception next looks (gibbed, say) stays among the contacts meanwhile, and
    ///         planning reads them: asking whether it presses the NPC is a plain no, not an error about coordinates on an entity
    ///         that is gone.
    /// </summary>
    [Test]
    public async Task TestDeletedHostileInSightDoesNotPress()
    {
        var (entManager, gridUid) = await SetUp();
        var soloSystem = entManager.System<KsNpcSoloSystem>();
        var perceptionSystem = entManager.System<NpcPerceptionSystem>();
        var timing = Server.ResolveDependency<IGameTiming>();

        await Server.WaitAssertion(() =>
        {
            var mobUid = SpawnAt(entManager, _companyMob, gridUid, 0, 0);
            var hostileUid = entManager.SpawnEntity(null, new EntityCoordinates(gridUid, new Vector2(1.5f, 0.5f)));
            var now = timing.CurTime;
            perceptionSystem.SetContact(mobUid, hostileUid, new NpcContact(NpcContactState.Visible,
                now, now, now, new EntityCoordinates(gridUid, new Vector2(1.5f, 0.5f)), default, null, Reacted: true));
            Assert.That(soloSystem.IsDue(mobUid, KsNpcSoloAction.FallBack), "setup: a hostile in sight a tile off presses it");

            entManager.DeleteEntity(hostileUid);
            Assert.That(soloSystem.IsDue(mobUid, KsNpcSoloAction.FallBack), Is.False, "a hostile that is gone presses nobody");
        });
    }

    private static int Ticks(IGameTiming timing, TimeSpan time)
    {
        return (int) Math.Ceiling(time.TotalSeconds * timing.TickRate);
    }

    private async Task<(IEntityManager EntManager, EntityUid GridUid)> SetUp()
    {
        var entManager = Server.EntMan;
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default;

        await Server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, Server.ResolveDependency<ITileDefinitionManager>(), map.MapId, map.Grid,
                new Vector2i(-2, -2), new Vector2i(12, 12)).Owner;
        });

        return (entManager, gridUid);
    }
}
