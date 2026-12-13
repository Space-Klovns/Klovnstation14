#nullable enable
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Fairness;
using Content.Server._KS14.NPC.Squad;
using Content.Server.NPC.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC.Fairness;

/// <summary>
///     Friendly fire for the untrained (<see cref="KsNpcFriendlyFireSystem"/>): an NPC with
///         <see cref="KsNpcFairnessComponent.FriendlyFire"/> fires with a friend in its line, in about the share of spells it is
///         set to, and its rounds hit the friend. Any other NPC, fairness settings or not, still holds
///         the shot and never hits its friend.
/// </summary>
public sealed class KsNpcCarelessFireTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    private readonly string _plainShooter = "KsCarelessFireTestPlainShooter";
    private readonly string _trainedShooter = "KsCarelessFireTestTrainedShooter";
    private readonly string _carelessShooter = "KsCarelessFireTestCarelessShooter";
    private readonly string _halfCareless = "KsCarelessFireTestHalfCareless";
    private readonly string _sturdyFriend = "KsCarelessFireTestSturdyFriend";
    private readonly string _gun = "KsCarelessFireTestGun";

    /// <summary>
    ///     Long enough for a shooter to have fired a few times, if it would.
    /// </summary>
    private const float FiringWindow = 3f;

    // No draw, so the friend in the way is all that holds a shot back. The friend takes a magazine without going down, as one
    //   lying down is no longer in the way. A straight gun, so every round goes where the fire-lane check looked.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsCarelessFireTestPlainShooter
  components:
  - type: Hands
  - type: CombatMode

- type: entity
  parent: KsCarelessFireTestPlainShooter
  id: KsCarelessFireTestTrainedShooter
  components:
  - type: KsNpcFairness
    draw:
      time: 0

- type: entity
  parent: KsCarelessFireTestPlainShooter
  id: KsCarelessFireTestCarelessShooter
  components:
  - type: KsNpcFairness
    draw:
      time: 0
    friendlyFire:
      fireAnywayChance: 1

- type: entity
  id: KsCarelessFireTestHalfCareless
  components:
  - type: KsNpcFairness
    friendlyFire:
      fireAnywayChance: 0.5
      spellTime: 1

- type: entity
  id: KsCarelessFireTestGun
  components:
  - type: Item
  - type: Gun
    fireRate: 4
    minAngle: 0
    maxAngle: 0
    selectedMode: SemiAuto
    availableModes:
    - SemiAuto
  - type: BasicEntityAmmoProvider
    proto: KsNpcTestBullet
    capacity: 100
    count: 100

- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsCarelessFireTestSturdyFriend
  components:
  - type: MobThresholds
    thresholds:
      0: Alive
      100000: Critical
      200000: Dead
";

    /// <summary>
    ///     A shooter with a friend two tiles ahead, in the line to a hostile behind it: only the careless one fires, and its
    ///         rounds hit the friend. One without the settings, or with fairness
    ///         settings but not these, holds fire and the friend is untouched.
    /// </summary>
    [TestCase(Shooter.Careless, true)]
    [TestCase(Shooter.Trained, false)]
    [TestCase(Shooter.Plain, false)]
    public async Task TestOnlyTheCarelessShootThroughAFriend(Shooter kind, bool firesThrough)
    {
        var (entManager, gridUid) = await SetUpOpenGrid();
        var prototype = kind switch
        {
            Shooter.Careless => _carelessShooter,
            Shooter.Trained => _trainedShooter,
            _ => _plainShooter,
        };

        EntityUid shooterUid = default;
        EntityUid gunUid = default;
        EntityUid friendUid = default;

        await Pair.Server.WaitPost(() =>
        {
            var targetUid = SpawnAt(entManager, NanoTrasenMob, gridUid, 5, 0);
            entManager.System<SharedGodmodeSystem>().EnableGodmode(targetUid);
            friendUid = SpawnAt(entManager, _sturdyFriend, gridUid, 2, 0);

            shooterUid = SpawnAt(entManager, prototype, gridUid, 0, 0);
            var handsSystem = entManager.System<SharedHandsSystem>();
            handsSystem.AddHand(shooterUid, "right", HandLocation.Right);
            gunUid = entManager.SpawnEntity(_gun, entManager.GetComponent<TransformComponent>(shooterUid).Coordinates);
            Assert.That(handsSystem.TryPickup(shooterUid, gunUid, "right"));

            var transformSystem = entManager.System<SharedTransformSystem>();
            var bearing = (transformSystem.GetWorldPosition(targetUid) - transformSystem.GetWorldPosition(shooterUid)).ToWorldAngle();
            transformSystem.SetWorldRotation(shooterUid, bearing);
            entManager.EnsureComponent<NPCRangedCombatComponent>(shooterUid).Target = targetUid;
        });

        var probe = entManager.System<KsFriendlyFireProbeSystem>();
        var startAmmo = 0;
        await Pair.Server.WaitPost(() =>
        {
            startAmmo = AmmoCount(entManager, gunUid);
            probe.Hits.Clear();
        });

        await RunSeconds(FiringWindow);

        await Pair.Server.WaitAssertion(() =>
        {
            var fired = AmmoCount(entManager, gunUid) < startAmmo;
            var friendHits = probe.Hits.Count(hit => hit.Target == friendUid && hit.Shooter == shooterUid);

            if (firesThrough)
            {
                Assert.That(fired, $"{kind}: should fire with its friend in the way");
                Assert.That(friendHits, Is.GreaterThan(0), $"{kind}: its rounds should hit the friend in the way");
            }
            else
            {
                Assert.That(fired, Is.False, $"{kind}: should hold fire with its friend in the way");
                Assert.That(friendHits, Is.Zero, $"{kind}: the friend should not be hit");
            }
        });
    }

    /// <summary>
    ///     Set to fire through a friend in half its spells, it does so in about half of them, and gives the same answer
    ///         throughout one: many NPCs at one moment, then again a few spells later.
    /// </summary>
    [Test]
    public async Task TestFiresAnywayAboutAsOftenAsSet()
    {
        var (entManager, gridUid) = await SetUpOpenGrid();
        const int count = 200;
        var shooters = new EntityUid[count];

        await Pair.Server.WaitPost(() =>
        {
            for (var i = 0; i < count; i++)
            {
                shooters[i] = entManager.SpawnEntity(_halfCareless, new EntityCoordinates(gridUid, Vector2.Zero));
            }
        });

        var chance = 0.5f;
        var spellTime = 1f;
        await Pair.Server.WaitPost(() =>
        {
            var fairnessComponent = entManager.GetComponent<KsNpcFairnessComponent>(shooters[0]);
            chance = fairnessComponent.FriendlyFire!.FireAnywayChance;
            spellTime = (float) fairnessComponent.FriendlyFire.SpellTime.TotalSeconds;
        });

        // Asked as the fire lane check asks it.
        bool FiresAnyway(EntityUid shooterUid)
        {
            var ev = new KsCanFireThroughFriendEvent();
            entManager.EventBus.RaiseLocalEvent(shooterUid, ref ev);
            return ev.CanFire;
        }

        var samples = 0;
        var firing = 0;

        for (var round = 0; round < 3; round++)
        {
            await Pair.Server.WaitAssertion(() =>
            {
                foreach (var shooterUid in shooters)
                {
                    var firesAnyway = FiresAnyway(shooterUid);
                    Assert.That(FiresAnyway(shooterUid), Is.EqualTo(firesAnyway), "one answer within a spell");
                    samples++;
                    if (firesAnyway)
                        firing++;
                }
            });

            await RunSeconds(spellTime * 2);
        }

        var share = (float) firing / samples;
        Assert.That(share, Is.InRange(chance - 0.12f, chance + 0.12f), $"fired anyway in {firing} of {samples}");
    }

    public enum Shooter
    {
        /// <summary>Fairness settings with friendly fire, always: fires through.</summary>
        Careless,
        /// <summary>Fairness settings without friendly fire: holds, as today.</summary>
        Trained,
        /// <summary>No fairness settings at all: holds, as today.</summary>
        Plain,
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
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-8, -5), new Vector2i(12, 5)).Owner;
        });

        return (entManager, gridUid);
    }
}
