#nullable enable
using System.Numerics;
using System.Text;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Fairness;
using Content.Server._KS14.NPC.Recovery;
using Content.Server.NPC.HTN;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC.Fairness;

/// <summary>
///     The lone survivor (<see cref="KsNpcLoneSurvivorSystem"/>): alone only with the settings, after a friendly NPC with them
///         went down within range and left no living one there, and only until company is back or its memory is up; one
///         always on its own never is. A lone hold that only its time ends, and no second until the re-arm is up. A raid
///         scavenger that lost its ally and then loses sight of its hostile holds a corner; one always on its own does not.
///         The root branches are in <see cref="KsOperativeHtnRootTest"/>.
/// </summary>
public sealed class KsNpcLoneSurvivorTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    private readonly string _loneMob = "KsLoneTestMob";
    private readonly string _noSettingsMob = "KsLoneTestMobNoSettings";
    private readonly string _shortHoldMob = "KsLoneTestMobShortHold";

    private static readonly EntProtoId WallPrototype = "WallSolid";

    // The module's.
    private readonly EntProtoId _scavenger = "KsMobRaidFootsoldierPistol";
    private readonly ProtoId<HTNCompoundPrototype> _scavengerRoot = "KsRaidFootsoldierCompound";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsLoneTestMob
  components:
  - type: KsNpcFairness
    draw:
      time: 0
    survive:
      aloneRange: 5
      loneMinHoldTime: 1000
      loneMaxHoldTime: 1000
      loneRearmTime: 1000

- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsLoneTestMobNoSettings
  components:
  - type: KsNpcFairness
    draw:
      time: 0

- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsLoneTestMobShortHold
  components:
  - type: KsNpcFairness
    draw:
      time: 0
    survive:
      aloneRange: 5
      loneMemory: 6
      loneMinHoldTime: 1
      loneMaxHoldTime: 1
      loneRearmTime: 2
";

    /// <summary>
    ///     Never alone always on its own. Alone once an ally within its range goes down and leaves it nobody near: a hostile,
    ///         an ally without the fairness component or one beyond its range is no company, a living ally back within it is.
    ///         No survivor when an ally goes down beyond its range, or with company left; never alone without the settings.
    /// </summary>
    [Test]
    public async Task TestAloneOnlyAfterAnAllyGoesDownNear()
    {
        var (entManager, grid) = await SetUp();
        var loneSystem = entManager.System<KsNpcLoneSurvivorSystem>();
        var mobStateSystem = entManager.System<MobStateSystem>();

        await Server.WaitAssertion(() =>
        {
            var mobUid = SpawnAt(entManager, _loneMob, grid, 0, 0);
            var range = (int) entManager.GetComponent<KsNpcFairnessComponent>(mobUid).Survive!.AloneRange!.Value;
            Assert.That(loneSystem.IsAloneInFight(mobUid), Is.False, "always on its own it is no survivor");
            Assert.That(loneSystem.IsLoneRetreatDue(mobUid), Is.False, "nor retreats alone");

            mobStateSystem.ChangeMobState(SpawnAt(entManager, _noSettingsMob, grid, range + 2, 0), MobState.Dead);
            Assert.That(loneSystem.IsAloneInFight(mobUid), Is.False, "an ally going down beyond its range leaves no survivor");

            var companyUid = SpawnAt(entManager, _loneMob, grid, 0, 2);
            mobStateSystem.ChangeMobState(SpawnAt(entManager, _noSettingsMob, grid, 1, 0), MobState.Dead);
            entManager.DeleteEntity(companyUid);
            Assert.That(loneSystem.IsAloneInFight(mobUid), Is.False, "one with company left when the ally went down is no survivor");

            mobStateSystem.ChangeMobState(SpawnAt(entManager, _noSettingsMob, grid, range - 1, 0), MobState.Critical);
            Assert.That(loneSystem.IsAloneInFight(mobUid), "an ally down within its range and nobody left: alone");

            var hostileUid = SpawnAt(entManager, NanoTrasenMob, grid, 1, 1);
            entManager.EnsureComponent<KsNpcFairnessComponent>(hostileUid);
            var plainAllyUid = SpawnAt(entManager, SyndicateMob, grid, 0, 1);
            var farAllyUid = SpawnAt(entManager, _loneMob, grid, range + 2, 2);
            Assert.That(loneSystem.IsAloneInFight(mobUid),
                "a hostile, an ally without the fairness component or one beyond its range is no company");
            entManager.DeleteEntity(hostileUid);
            entManager.DeleteEntity(plainAllyUid);
            entManager.DeleteEntity(farAllyUid);

            var allyUid = SpawnAt(entManager, _loneMob, grid, range - 1, 2);
            Assert.That(loneSystem.IsAloneInFight(mobUid), Is.False, "a living ally back within its range is company");

            var noSettingsUid = SpawnAt(entManager, _noSettingsMob, grid, 0, 8);
            mobStateSystem.ChangeMobState(allyUid, MobState.Dead);
            Assert.That(loneSystem.IsAloneInFight(noSettingsUid), Is.False, "without the settings it is never alone");
            Assert.That(loneSystem.IsLoneRetreatDue(noSettingsUid), Is.False, "nor retreats alone");
        });
    }

    /// <summary>
    ///     A survivor stops being alone once its <see cref="KsNpcSurviveSettings.LoneMemory"/> is up.
    /// </summary>
    [Test]
    public async Task TestSurvivorForgetsAfterItsMemory()
    {
        var (entManager, grid) = await SetUp();
        var loneSystem = entManager.System<KsNpcLoneSurvivorSystem>();
        var timing = Server.ResolveDependency<IGameTiming>();
        EntityUid mobUid = default;
        KsNpcSurviveSettings settings = default!;

        await Server.WaitAssertion(() =>
        {
            mobUid = MakeSurvivor(entManager, grid, _shortHoldMob);
            settings = entManager.GetComponent<KsNpcFairnessComponent>(mobUid).Survive!;
            Assert.That(loneSystem.IsAloneInFight(mobUid), "its ally down, it should be alone");
        });

        await Pair.RunTicksSync(Ticks(timing, settings.LoneMemory!.Value) - 5);
        await Server.WaitAssertion(() => Assert.That(loneSystem.IsAloneInFight(mobUid), "still within its memory"));

        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() => Assert.That(loneSystem.IsAloneInFight(mobUid), Is.False, "its memory up"));
    }

    /// <summary>
    ///     A lone hold holds whatever its health, only its time ends it, and no second lone retreat comes while it holds nor
    ///         until its re-arm is up after; then one is due again.
    /// </summary>
    [Test]
    public async Task TestLoneHoldEndsAfterItsTimeAndRearms()
    {
        var (entManager, grid) = await SetUp();
        var loneSystem = entManager.System<KsNpcLoneSurvivorSystem>();
        var recoverySystem = entManager.System<NpcRecoverySystem>();
        var timing = Server.ResolveDependency<IGameTiming>();
        EntityUid mobUid = default;
        KsNpcSurviveSettings settings = default!;

        await Server.WaitPost(() =>
        {
            mobUid = MakeSurvivor(entManager, grid, _shortHoldMob);
            settings = entManager.GetComponent<KsNpcFairnessComponent>(mobUid).Survive!;

            Assert.That(loneSystem.IsLoneRetreatDue(mobUid), "alone, a lone retreat should be due");
            loneSystem.StartLoneHold(mobUid);
            recoverySystem.UpdateNow();
        });

        await Pair.RunTicksSync(1);

        await Server.WaitAssertion(() =>
        {
            Assert.That(recoverySystem.IsRecovering(mobUid), "it should hold, unhurt as it is");
            Assert.That(loneSystem.IsLoneRetreatDue(mobUid), Is.False, "and not retreat again while it holds");
        });

        await Pair.RunTicksSync(Ticks(timing, settings.LoneMaxHoldTime) + 1);
        await Server.WaitPost(() => recoverySystem.UpdateNow());
        await Pair.RunTicksSync(1);

        await Server.WaitAssertion(() =>
        {
            Assert.That(recoverySystem.IsRecovering(mobUid), Is.False, "its hold time up, it should fight again");
            Assert.That(loneSystem.IsLoneRetreatDue(mobUid), Is.False, "and not retreat alone again before its re-arm is up");
        });

        await Pair.RunTicksSync(Ticks(timing, settings.LoneRearmTime) + 1);

        await Server.WaitAssertion(() =>
            Assert.That(loneSystem.IsLoneRetreatDue(mobUid), "re-armed and still alone, it should retreat again"));
    }

    /// <summary>
    ///     A raid scavenger fighting a hostile that then gets out of its sight behind a wall holds in both cases: one whose ally
    ///         beside it went down holds a corner (a lone hold), one always on its own sets up watching the way in (a solo
    ///         ambush: the hostile was last seen farther than its check range). Either way it does not walk after it. Times are
    ///         the prototype's (it waits for the lost contact to age out of its memory at most).
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task TestLoneScavengerHoldsWhenItLosesSight(bool survivor)
    {
        if (!Server.ProtoMan.HasIndex(_scavengerRoot))
            Assert.Ignore("the raid scavengers are in the private _KsModule submodule, which is not present");

        var entManager = Server.EntMan;
        var transformSystem = entManager.System<SharedTransformSystem>();
        var recoverySystem = entManager.System<NpcRecoverySystem>();
        var godmodeSystem = entManager.System<SharedGodmodeSystem>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default, hostileUid = default, scavengerUid = default;

        await Server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, Server.ResolveDependency<ITileDefinitionManager>(), map.MapId, map.Grid,
                new Vector2i(-6, -10), new Vector2i(14, 10)).Owner;
            GiveGravity(entManager, gridUid);

            // A wall column with a doorway in line with the hostile: it steps behind the wall later.
            for (var y = -9; y <= 9; y++)
            {
                if (y != 0)
                    entManager.SpawnAttachedTo(WallPrototype, new EntityCoordinates(gridUid, new Vector2(2.5f, y + 0.5f)));
            }

            hostileUid = SpawnAt(entManager, NanoTrasenMob, gridUid, 0, 0);
            godmodeSystem.EnableGodmode(hostileUid);

            scavengerUid = entManager.SpawnAttachedTo(_scavenger, new EntityCoordinates(gridUid, new Vector2(6.5f, 0.5f)));
            godmodeSystem.EnableGodmode(scavengerUid); // a hurt one breaks off instead
            Assert.That(entManager.GetComponent<KsNpcFairnessComponent>(scavengerUid).Survive?.AloneRange, Is.Not.Null,
                "the scavenger should have an alone range");

            if (survivor)
            {
                var allyUid = entManager.SpawnAttachedTo(_scavenger, new EntityCoordinates(gridUid, new Vector2(6.5f, 2.5f)));
                entManager.System<MobStateSystem>().ChangeMobState(allyUid, MobState.Dead);
            }
        });

        // A fight first: it has to have seen the hostile to lose it.
        await Pair.RunTicksSync(60);
        await Server.WaitPost(() =>
            transformSystem.SetCoordinates(hostileUid, new EntityCoordinates(gridUid, new Vector2(-3.5f, -7.5f))));

        var log = new StringBuilder();
        var held = false;

        for (var tick = 0; tick < 450 && !held; tick += 5)
        {
            await Pair.RunTicksSync(5);
            await Server.WaitPost(() =>
            {
                held |= recoverySystem.IsRecovering(scavengerUid);

                if (tick % 60 == 0)
                {
                    var plan = entManager.GetComponent<HTNComponent>(scavengerUid).Plan;
                    log.AppendLine($"+{tick}: at {transformSystem.GetWorldPosition(scavengerUid)}, branches " +
                        $"{(plan == null ? "none" : string.Join(",", plan.BranchTraversalRecord))}, held {held}");
                }
            });
        }

        Assert.That(held, $"held a corner (survivor) or watched the way in (always solo): survivor {survivor}\n{log}");
    }

    /// <summary>
    ///     Spawns <paramref name="prototype"/> with an ally beside it, and puts the ally down: a lone survivor.
    /// </summary>
    private EntityUid MakeSurvivor(IEntityManager entManager, EntityUid gridUid, string prototype)
    {
        var mobUid = SpawnAt(entManager, prototype, gridUid, 0, 0);
        entManager.System<MobStateSystem>().ChangeMobState(SpawnAt(entManager, _noSettingsMob, gridUid, 1, 0), MobState.Dead);
        return mobUid;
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
