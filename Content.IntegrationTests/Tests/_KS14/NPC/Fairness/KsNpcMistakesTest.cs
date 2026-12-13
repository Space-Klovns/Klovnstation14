#nullable enable
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Fairness;
using Content.Server.NPC.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Power.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC.Fairness;

/// <summary>
///     Visible mistakes (<see cref="KsNpcMistakesSettings"/>). Hesitation (<see cref="KsNpcHesitationSystem"/>): a comrade
///         dropping in range and in sight holds its fire for the hesitation, then it fires; one out of range, behind a wall, or
///         an NPC without the settings fires at once. Reloading in the open (<see cref="KsNpcOpenReloadSystem"/>): rolled when
///         the gun runs dry, once per <see cref="KsNpcMistakesSettings.OpenReloadRollCooldown"/>, never at chance 0, always at
///         1, never without the settings. The HTN side is in <c>KsOperativeHtnRootTest.Mistakes</c>.
/// </summary>
public sealed class KsNpcMistakesTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly string _plainShooter = "KsMistakesTestPlainShooter";
    private readonly string _shakenShooter = "KsMistakesTestShooter";
    private readonly string _comrade = "KsMistakesTestComrade";
    private readonly string _openReloader = "KsMistakesTestOpenReloader";
    private readonly string _neverOpenReloader = "KsMistakesTestNeverOpenReloader";
    private readonly string _laserGun = "WeaponLaserCarbine";

    private static readonly EntProtoId WallPrototype = "WallSolid";

    /// <summary>
    ///     How soon a shooter that does not hesitate fires: the gun comes up only so fast after it is picked up.
    /// </summary>
    private const float ControlFireTime = 1f;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsMistakesTestPlainShooter
  components:
  - type: Hands
  - type: CombatMode
  - type: NpcPerception
    darkAimLightLevel: 0
  - type: KsNpcFairness
    draw:
      time: 0

- type: entity
  parent: KsMistakesTestPlainShooter
  id: KsMistakesTestShooter
  components:
  - type: KsNpcFairness
    draw:
      time: 0
    mistakes:
      minHesitateTime: 3
      maxHesitateTime: 3
      hesitateRange: 4

- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsMistakesTestComrade
  components:
  - type: KsNpcFairness
    draw:
      time: 0

- type: entity
  parent: KsMistakesTestPlainShooter
  id: KsMistakesTestOpenReloader
  components:
  - type: KsNpcFairness
    draw:
      time: 0
    mistakes:
      openReloadChance: 1
      openReloadRollCooldown: 2

- type: entity
  parent: KsMistakesTestPlainShooter
  id: KsMistakesTestNeverOpenReloader
  components:
  - type: KsNpcFairness
    draw:
      time: 0
    mistakes:
      openReloadChance: 0
      openReloadRollCooldown: 2
";

    public enum HesitateCase
    {
        /// <summary>The comrade drops in range and in sight: it hesitates.</summary>
        InSight,
        /// <summary>The shooter has no mistakes settings: it fires at once.</summary>
        NoSettings,
        /// <summary>The comrade drops beyond the hesitation range: it fires at once.</summary>
        OutOfRange,
        /// <summary>The comrade drops in range behind a wall: it fires at once.</summary>
        BehindWall,
    }

    /// <summary>
    ///     A comrade dropping in range and in sight: no shot before 0.8 of the hesitation, one within half a second of its end.
    ///         Otherwise a shot within <see cref="ControlFireTime"/>, well before the hesitation could have let it.
    /// </summary>
    [TestCase(HesitateCase.InSight)]
    [TestCase(HesitateCase.NoSettings)]
    [TestCase(HesitateCase.OutOfRange)]
    [TestCase(HesitateCase.BehindWall)]
    public async Task TestComradeDroppingHoldsFire(HesitateCase hesitateCase)
    {
        var (entManager, gridUid) = await SetUpOpenGrid();
        EntityUid gunUid = default;
        var hesitateTime = 0f;

        await Pair.Server.WaitPost(() =>
        {
            var prototype = hesitateCase == HesitateCase.NoSettings ? _plainShooter : _shakenShooter;
            var (shooterUid, targetUid, spawnedGunUid) = SpawnArmedShooter(entManager, gridUid, prototype, _laserGun);
            gunUid = spawnedGunUid;

            // The shaken shooter's, also for the no-settings case: what it would have waited.
            Assert.That(Pair.Server.ProtoMan.Index(_shakenShooter)
                .TryComp<KsNpcFairnessComponent>(out var shakenComponent, entManager.ComponentFactory));
            hesitateTime = (float) shakenComponent!.Mistakes!.MaxHesitateTime.TotalSeconds;

            // In range: 3 tiles off, under the 4 of the settings, to the side away from the target; out of range: 5 off.
            var comradeY = hesitateCase == HesitateCase.OutOfRange ? -5 : -3;
            if (hesitateCase == HesitateCase.BehindWall)
            {
                for (var x = -1; x <= 1; x++)
                {
                    SpawnAt(entManager, WallPrototype, gridUid, x, -2);
                }
            }

            var comradeUid = SpawnAt(entManager, _comrade, gridUid, 0, comradeY);
            entManager.System<MobStateSystem>().ChangeMobState(comradeUid, MobState.Dead);

            entManager.EnsureComponent<NPCRangedCombatComponent>(shooterUid).Target = targetUid;
        });

        Assert.That(hesitateTime * 0.8f, Is.GreaterThan(ControlFireTime), "precondition: a hesitation long enough to tell from none");

        var startAmmo = AmmoCount(entManager, gunUid);
        Assert.That(startAmmo, Is.GreaterThan(0));

        if (hesitateCase != HesitateCase.InSight)
        {
            await RunSeconds(ControlFireTime);
            Assert.That(AmmoCount(entManager, gunUid), Is.LessThan(startAmmo), $"{hesitateCase}: it should not hesitate, but fire at once");
            return;
        }

        await RunSeconds(hesitateTime * 0.8f);
        Assert.That(AmmoCount(entManager, gunUid), Is.EqualTo(startAmmo), $"it fired during its {hesitateTime}s hesitation");

        await RunSeconds(hesitateTime * 0.2f + 0.5f);
        Assert.That(AmmoCount(entManager, gunUid), Is.LessThan(startAmmo), $"it should fire once its {hesitateTime}s hesitation is over");
    }

    public enum OpenReloadCase
    {
        /// <summary>Chance 1: always in the open.</summary>
        Always,
        /// <summary>Chance 0: never.</summary>
        Never,
        /// <summary>No mistakes settings: never rolled.</summary>
        NoSettings,
    }

    /// <summary>
    ///     Firing its last round rolls the open reload: chance 1 always reloads in the open, 0 never, and without the settings
    ///         nothing is rolled. A round that leaves ammo in the gun rolls nothing.
    /// </summary>
    [TestCase(OpenReloadCase.Always)]
    [TestCase(OpenReloadCase.Never)]
    [TestCase(OpenReloadCase.NoSettings)]
    public async Task TestRunningDryRollsTheOpenReload(OpenReloadCase openReloadCase)
    {
        var (entManager, gridUid) = await SetUpOpenGrid();
        var openReloadSystem = entManager.System<KsNpcOpenReloadSystem>();
        var prototype = openReloadCase switch
        {
            OpenReloadCase.Always => _openReloader,
            OpenReloadCase.Never => _neverOpenReloader,
            _ => _plainShooter,
        };

        EntityUid shooterUid = default;
        EntityUid gunUid = default;

        await Pair.Server.WaitPost(() =>
        {
            (shooterUid, var targetUid, gunUid) = SpawnArmedShooter(entManager, gridUid, prototype, _laserGun);
            LeaveShots(entManager, gunUid, 2);
            entManager.EnsureComponent<NPCRangedCombatComponent>(shooterUid).Target = targetUid;
        });

        await RunUntilAmmo(entManager, gunUid, 1);

        await Pair.Server.WaitAssertion(() =>
        {
            Assert.That(AmmoCount(entManager, gunUid), Is.EqualTo(1), "the test needs one shot fired and one round left");
            Assert.That(entManager.GetComponent<KsNpcFairnessComponent>(shooterUid).OpenReloadRolledAt, Is.Null,
                "a round left in the gun should roll nothing");
        });

        await RunUntilAmmo(entManager, gunUid, 0);

        await Pair.Server.WaitAssertion(() =>
        {
            Assert.That(AmmoCount(entManager, gunUid), Is.Zero, "the test needs the gun fired dry");
            Assert.Multiple(() =>
            {
                Assert.That(entManager.GetComponent<KsNpcFairnessComponent>(shooterUid).OpenReloadRolledAt,
                    openReloadCase == OpenReloadCase.NoSettings ? Is.Null : Is.Not.Null,
                    "running dry should roll the open reload only with the settings");
                Assert.That(openReloadSystem.IsOpenReloadDue(shooterUid), Is.EqualTo(openReloadCase == OpenReloadCase.Always),
                    "chance 1 should always reload in the open, 0 and no settings never");
            });
        });
    }

    /// <summary>
    ///     Runs a tick at a time until the gun is down to <paramref name="rounds"/>, for up to a few seconds.
    /// </summary>
    private async Task RunUntilAmmo(IEntityManager entManager, EntityUid gunUid, int rounds)
    {
        for (var i = 0; i < 300; i++)
        {
            var left = 0;
            await Pair.Server.WaitPost(() => left = AmmoCount(entManager, gunUid));
            if (left <= rounds)
                return;

            await Pair.RunTicksSync(1);
        }
    }

    /// <summary>
    ///     A roll stands for its cooldown: running dry again within it rolls nothing (the roll's time is kept), and the decision
    ///         lapses with it. After it, running dry rolls anew.
    /// </summary>
    [Test]
    public async Task TestOpenReloadRolledOncePerOccasion()
    {
        var (entManager, gridUid) = await SetUpOpenGrid();
        var openReloadSystem = entManager.System<KsNpcOpenReloadSystem>();
        var timing = Pair.Server.ResolveDependency<IGameTiming>();
        EntityUid shooterUid = default;
        TimeSpan firstRoll = default;
        var cooldown = 0f;

        await Pair.Server.WaitAssertion(() =>
        {
            shooterUid = SpawnAt(entManager, _openReloader, gridUid, 0, 0);
            var fairnessComponent = entManager.GetComponent<KsNpcFairnessComponent>(shooterUid);
            cooldown = (float) fairnessComponent.Mistakes!.OpenReloadRollCooldown.TotalSeconds;

            openReloadSystem.NoteRanDry((shooterUid, fairnessComponent));
            firstRoll = fairnessComponent.OpenReloadRolledAt!.Value;
            Assert.That(openReloadSystem.IsOpenReloadDue(shooterUid));
        });

        await RunSeconds(cooldown * 0.5f);

        await Pair.Server.WaitAssertion(() =>
        {
            var fairnessComponent = entManager.GetComponent<KsNpcFairnessComponent>(shooterUid);
            openReloadSystem.NoteRanDry((shooterUid, fairnessComponent));
            Assert.That(fairnessComponent.OpenReloadRolledAt, Is.EqualTo(firstRoll), "running dry within the cooldown should not roll again");
            Assert.That(openReloadSystem.IsOpenReloadDue(shooterUid), "the roll should still stand within its cooldown");
        });

        await RunSeconds(cooldown * 0.5f + 0.1f);

        await Pair.Server.WaitAssertion(() =>
        {
            var fairnessComponent = entManager.GetComponent<KsNpcFairnessComponent>(shooterUid);
            Assert.That(openReloadSystem.IsOpenReloadDue(shooterUid), Is.False, "the roll should lapse with its cooldown");

            openReloadSystem.NoteRanDry((shooterUid, fairnessComponent));
            Assert.That(fairnessComponent.OpenReloadRolledAt, Is.EqualTo(timing.CurTime), "running dry after the cooldown should roll anew");
        });
    }

    private (EntityUid Shooter, EntityUid Target, EntityUid Gun) SpawnArmedShooter(IEntityManager entManager,
        EntityUid gridUid,
        string prototype,
        string gun)
    {
        var shooterUid = SpawnAt(entManager, prototype, gridUid, 0, 0);
        var targetUid = SpawnAt(entManager, NanoTrasenMob, gridUid, 5, 0);
        entManager.System<SharedGodmodeSystem>().EnableGodmode(targetUid);

        var transformSystem = entManager.System<SharedTransformSystem>();
        var bearing = (transformSystem.GetWorldPosition(targetUid) - transformSystem.GetWorldPosition(shooterUid)).ToWorldAngle();
        transformSystem.SetWorldRotation(shooterUid, bearing);

        var handsSystem = entManager.System<SharedHandsSystem>();
        handsSystem.AddHand(shooterUid, "right", HandLocation.Right);
        var gunUid = entManager.SpawnEntity(gun, entManager.GetComponent<TransformComponent>(shooterUid).Coordinates);
        Assert.That(handsSystem.TryPickup(shooterUid, gunUid, "right"));

        return (shooterUid, targetUid, gunUid);
    }

    /// <summary>
    ///     Leaves exactly <paramref name="shots"/> in the battery gun.
    /// </summary>
    private static void LeaveShots(IEntityManager entManager, EntityUid gunUid, int shots)
    {
        var fireCost = entManager.GetComponent<BatteryAmmoProviderComponent>(gunUid).FireCost;
        entManager.System<SharedBatterySystem>().SetCharge(gunUid, fireCost * shots);

        Assert.That(AmmoCount(entManager, gunUid), Is.EqualTo(shots), "the test needs the shots it asked for");
    }

    private static int AmmoCount(IEntityManager entManager, EntityUid gunUid)
    {
        var ev = new GetAmmoCountEvent();
        entManager.EventBus.RaiseLocalEvent(gunUid, ref ev);
        return ev.Count;
    }

    private async Task<(IEntityManager EntManager, EntityUid GridUid)> SetUpOpenGrid()
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default;

        await server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-6, -6), new Vector2i(12, 5)).Owner;
        });

        return (entManager, gridUid);
    }
}
