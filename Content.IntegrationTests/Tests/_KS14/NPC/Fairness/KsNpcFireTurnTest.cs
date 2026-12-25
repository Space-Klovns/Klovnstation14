#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Fairness;
using Content.Server.NPC.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Server.NPC.HTN;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC.Fairness;

/// <summary>
///     Fire turns (<see cref="KsNpcFireTurnSystem"/>): no more NPCs with <see cref="KsNpcFairnessComponent.FireTurns"/> shoot one
///         target at once than their limit; a turn passes on when its holder stops fighting, dies, is deleted or shoots at
///         something else, and when it stops firing, once its hold runs out. NPCs without fire turns all fire, beside a holder
///         too. The target's turns go with its last holder. A raid scavenger left without a turn takes cover rather than stand
///         there.
/// </summary>
public sealed class KsNpcFireTurnTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    private readonly string _plainShooter = "KsFireTurnTestPlainShooter";
    private readonly string _oneShooter = "KsFireTurnTestShooterOne";
    private readonly string _twoShooter = "KsFireTurnTestShooterTwo";
    private readonly string _gun = "WeaponLaserCarbine";

    // The module's.
    private readonly EntProtoId _scavenger = "KsMobRaidFootsoldierPistol";
    private readonly ProtoId<HTNCompoundPrototype> _scavengerRoot = "KsRaidFootsoldierCompound";

    private static readonly EntProtoId WallPrototype = "WallSolid";

    /// <summary>
    ///     Long enough for any of the shooters to have fired a few times, if it could.
    /// </summary>
    private const float FiringWindow = 3f;

    // No draw, so turns are all that hold a shot back; a hold long enough to tell a turn freed at once from one run out.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsFireTurnTestPlainShooter
  components:
  - type: Hands
  - type: CombatMode

- type: entity
  parent: KsFireTurnTestPlainShooter
  id: KsFireTurnTestShooterOne
  components:
  - type: KsNpcFairness
    draw:
      time: 0
    fireTurns:
      maxShooters: 1
      holdTime: 3

- type: entity
  parent: KsFireTurnTestPlainShooter
  id: KsFireTurnTestShooterTwo
  components:
  - type: KsNpcFairness
    draw:
      time: 0
    fireTurns:
      maxShooters: 2
      holdTime: 3
";

    public enum Mix
    {
        /// <summary>Three with a limit of one: one fires.</summary>
        LimitOne,
        /// <summary>Three with a limit of two: two fire.</summary>
        LimitTwo,
        /// <summary>Three without fire turns: all fire.</summary>
        Control,
        /// <summary>One with a limit of one and two without: all fire, the two never counted nor held back.</summary>
        OneLimitedTwoPlain,
    }

    /// <summary>
    ///     Three shooters on one target. Over <see cref="FiringWindow"/>, only as many fire as the limit allows; without fire
    ///         turns, every one does.
    /// </summary>
    [TestCase(Mix.LimitOne, 1)]
    [TestCase(Mix.LimitTwo, 2)]
    [TestCase(Mix.Control, 3)]
    [TestCase(Mix.OneLimitedTwoPlain, 3)]
    public async Task TestOnlySoManyFire(Mix mix, int expectedFiring)
    {
        var (entManager, gridUid) = await SetUpOpenGrid();
        var prototypes = mix switch
        {
            Mix.LimitOne => new[] { _oneShooter, _oneShooter, _oneShooter },
            Mix.LimitTwo => new[] { _twoShooter, _twoShooter, _twoShooter },
            Mix.Control => new[] { _plainShooter, _plainShooter, _plainShooter },
            _ => new[] { _oneShooter, _plainShooter, _plainShooter },
        };

        var (shooters, guns, targetUid) = await SpawnSquad(entManager, gridUid, prototypes);
        var startAmmo = guns.Select(gunUid => AmmoCount(entManager, gunUid)).ToArray();

        await RunSeconds(FiringWindow);

        var firing = FiringIndices(entManager, guns, startAmmo);
        Assert.That(firing, Has.Count.EqualTo(expectedFiring), $"{mix}: expected {expectedFiring} of 3 to fire, saw {firing.Count}");

        if (mix is Mix.LimitOne or Mix.LimitTwo)
        {
            await Pair.Server.WaitPost(() =>
            {
                var holders = entManager.GetComponent<KsNpcFireTurnsComponent>(targetUid).Holders.Keys;
                Assert.That(holders, Is.EquivalentTo(firing.Select(index => shooters[index])), "the turns are the firing shooters'");
            });
        }
    }

    public enum Handover
    {
        /// <summary>Its ranged combat ends: the turn frees at once.</summary>
        StopsFighting,
        /// <summary>It dies: the turn frees at once.</summary>
        Dies,
        /// <summary>It is deleted: the turn frees at once.</summary>
        Deleted,
        /// <summary>It turns on another target: this one's turn frees at once.</summary>
        ShootsElsewhere,
        /// <summary>It loses its gun: the turn frees once its hold runs out, not before.</summary>
        StopsFiring,
    }

    /// <summary>
    ///     Limit one, two shooters: the one firing stops, and the other takes over: at once, or for a holder that just stops
    ///         firing, once the hold runs out. Before the handover the other never fires.
    /// </summary>
    [TestCase(Handover.StopsFighting)]
    [TestCase(Handover.Dies)]
    [TestCase(Handover.Deleted)]
    [TestCase(Handover.ShootsElsewhere)]
    [TestCase(Handover.StopsFiring)]
    public async Task TestTurnPassesOn(Handover handover)
    {
        var (entManager, gridUid) = await SetUpOpenGrid();
        var (shooters, guns, _) = await SpawnSquad(entManager, gridUid, new[] { _oneShooter, _oneShooter });
        var holdTime = (float) entManager.GetComponent<KsNpcFairnessComponent>(shooters[0]).FireTurns!.HoldTime.TotalSeconds;

        var startAmmo = guns.Select(gunUid => AmmoCount(entManager, gunUid)).ToArray();
        await RunSeconds(FiringWindow);
        var firing = FiringIndices(entManager, guns, startAmmo);
        Assert.That(firing, Has.Count.EqualTo(1), "precondition: one of the two fires");

        var holder = firing[0];
        var waiter = 1 - holder;
        var waiterAmmo = AmmoCount(entManager, guns[waiter]);
        Assert.That(waiterAmmo, Is.EqualTo(startAmmo[waiter]), "the other never fired");

        await Pair.Server.WaitPost(() =>
        {
            var holderUid = shooters[holder];
            switch (handover)
            {
                case Handover.StopsFighting:
                    entManager.RemoveComponent<NPCRangedCombatComponent>(holderUid);
                    break;
                case Handover.Dies:
                    entManager.System<MobStateSystem>().ChangeMobState(holderUid, MobState.Dead);
                    break;
                case Handover.Deleted:
                    entManager.DeleteEntity(holderUid);
                    break;
                case Handover.ShootsElsewhere:
                    var otherTargetUid = SpawnAt(entManager, NanoTrasenMob, gridUid, -5, 0);
                    entManager.System<SharedGodmodeSystem>().EnableGodmode(otherTargetUid);
                    entManager.GetComponent<NPCRangedCombatComponent>(holderUid).Target = otherTargetUid;
                    break;
                case Handover.StopsFiring:
                    entManager.DeleteEntity(guns[holder]);
                    break;
            }
        });

        if (handover == Handover.StopsFiring)
        {
            await RunSeconds(holdTime * 0.8f);
            Assert.That(AmmoCount(entManager, guns[waiter]), Is.EqualTo(waiterAmmo), "the holder's turn is held for its hold time");
            await RunSeconds(holdTime * 0.2f + 1f);
        }
        else
        {
            // Well inside the hold: only a turn freed at once lets it fire by then.
            await RunSeconds(holdTime * 0.5f);
        }

        Assert.That(AmmoCount(entManager, guns[waiter]), Is.LessThan(waiterAmmo), $"{handover}: the other should have taken over the turn");
    }

    public enum Leaving
    {
        /// <summary>It dies.</summary>
        Dies,
        /// <summary>It loses its fairness component, fire turns and all.</summary>
        LosesFairness,
        /// <summary>It is deleted.</summary>
        Deleted,
    }

    /// <summary>
    ///     The only holder leaves, with nobody else after a turn: the target's turns component goes at once, rather than stay
    ///         on it with a stale holder until some other shooter tries for a turn.
    /// </summary>
    [TestCase(Leaving.Dies)]
    [TestCase(Leaving.LosesFairness)]
    [TestCase(Leaving.Deleted)]
    public async Task TestTurnsLeaveWithTheLastHolder(Leaving leaving)
    {
        var (entManager, gridUid) = await SetUpOpenGrid();
        var (shooters, guns, targetUid) = await SpawnSquad(entManager, gridUid, new[] { _oneShooter });
        var startAmmo = AmmoCount(entManager, guns[0]);

        await RunSeconds(FiringWindow);

        await Pair.Server.WaitPost(() =>
        {
            Assert.That(AmmoCount(entManager, guns[0]), Is.LessThan(startAmmo), "precondition: it fired");
            Assert.That(entManager.HasComponent<KsNpcFireTurnsComponent>(targetUid), "precondition: it holds a turn");

            switch (leaving)
            {
                case Leaving.Dies:
                    entManager.System<MobStateSystem>().ChangeMobState(shooters[0], MobState.Dead);
                    break;
                case Leaving.LosesFairness:
                    entManager.RemoveComponent<KsNpcFairnessComponent>(shooters[0]);
                    break;
                case Leaving.Deleted:
                    entManager.DeleteEntity(shooters[0]);
                    break;
            }
        });

        await Pair.RunTicksSync(1);

        await Pair.Server.WaitAssertion(() =>
        {
            Assert.That(entManager.HasComponent<KsNpcFireTurnsComponent>(targetUid), Is.False,
                $"{leaving}: the target should keep no turns once its last holder has left");
        });
    }

    /// <summary>
    ///     Two raid scavengers (limit one) in sight of a hostile, a doorway to each side: the one without a turn gets out of the
    ///         hostile's sight rather than stand there aiming, while the other fires. Without fire turns, neither leaves.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task TestScavengerWithoutATurnTakesCover(bool fireTurns)
    {
        if (!Server.ProtoMan.HasIndex(_scavengerRoot))
            Assert.Ignore("the raid scavengers are in the private _KsModule submodule, which is not present");

        var entManager = Server.EntMan;
        var transformSystem = entManager.System<SharedTransformSystem>();
        var interactionSystem = entManager.System<SharedInteractionSystem>();
        var godmodeSystem = entManager.System<SharedGodmodeSystem>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default, hostileUid = default;
        var scavengers = new EntityUid[2];

        await Server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, Server.ResolveDependency<ITileDefinitionManager>(), map.MapId, map.Grid,
                new Vector2i(-6, -10), new Vector2i(14, 10)).Owner;
            GiveGravity(entManager, gridUid);

            // A wall column right behind the scavengers, with a doorway to each side: hidden floor a few steps from either. Not a
            //      doorway behind either: they keep further off the hostile than this (MaxFiringDistance), and backing off
            //      through one took a scavenger out of sight now and then, fire turns or not.
            for (var y = -9; y <= 9; y++)
            {
                if (y is not (-2 or 4))
                    entManager.SpawnAttachedTo(WallPrototype, new EntityCoordinates(gridUid, new Vector2(6.5f, y + 0.5f)));
            }

            hostileUid = SpawnAt(entManager, NanoTrasenMob, gridUid, 0, 0);
            godmodeSystem.EnableGodmode(hostileUid);

            for (var i = 0; i < scavengers.Length; i++)
            {
                scavengers[i] = entManager.SpawnAttachedTo(_scavenger, new EntityCoordinates(gridUid, new Vector2(5.5f, 0.5f + i * 2)));
                godmodeSystem.EnableGodmode(scavengers[i]);

                if (!fireTurns)
                    entManager.RemoveComponent<KsNpcFairnessComponent>(scavengers[i]);
            }
        });

        await Server.WaitAssertion(() =>
        {
            foreach (var scavengerUid in scavengers)
            {
                Assert.That(entManager.TryGetComponent<KsNpcFairnessComponent>(scavengerUid, out var fairnessComponent) &&
                    fairnessComponent.FireTurns != null, Is.EqualTo(fireTurns), "the scavenger's fire turns, as the case wants");
            }
        });

        var hidden = new bool[scavengers.Length];
        var shot = new bool[scavengers.Length];
        var log = new StringBuilder();

        var lastAmmo = new int[scavengers.Length];
        var startPositions = new Vector2[scavengers.Length];
        var firstHider = -1;
        var otherHadFired = false;
        await Server.WaitPost(() =>
        {
            for (var i = 0; i < scavengers.Length; i++)
            {
                lastAmmo[i] = ScavengerAmmo(entManager, scavengers[i]);
                startPositions[i] = transformSystem.GetWorldPosition(scavengers[i]);
            }
        });

        // Whether each has gone somewhere out of the hostile's sight (a step at least: not a flicker of the sight check where
        //      it stands), and whether it has fired since the last look (fewer rounds: a reload
        //      only ever adds).
        void Sample()
        {
            for (var i = 0; i < scavengers.Length; i++)
            {
                var moved = (transformSystem.GetWorldPosition(scavengers[i]) - startPositions[i]).Length() > 1f;
                if (moved && !interactionSystem.InRangeUnobstructed(scavengers[i], hostileUid, range: 40f, collisionMask: CollisionGroup.Opaque))
                {
                    if (firstHider < 0)
                    {
                        firstHider = i;
                        otherHadFired = shot[1 - i];
                        var holders = entManager.TryGetComponent<KsNpcFireTurnsComponent>(hostileUid, out var fireTurnsComponent)
                            ? string.Join(",", fireTurnsComponent.Holders.Keys)
                            : "none";
                        log.AppendLine($"first hidden: {scavengers[i]} at {transformSystem.GetWorldPosition(scavengers[i])}, " +
                            $"shot [{string.Join(",", shot)}], turn holders {holders}");
                    }

                    hidden[i] = true;
                }

                var ammo = ScavengerAmmo(entManager, scavengers[i]);
                if (ammo < lastAmmo[i])
                    shot[i] = true;
                lastAmmo[i] = ammo;
            }
        }

        for (var tick = 0; tick < 600 && !(hidden.Any(isHidden => isHidden) && shot.Any(hasShot => hasShot)); tick += 5)
        {
            await Pair.RunTicksSync(5);
            await Server.WaitPost(() =>
            {
                Sample();

                if (tick % 60 == 0)
                {
                    foreach (var scavengerUid in scavengers)
                    {
                        var htnComponent = entManager.GetComponent<HTNComponent>(scavengerUid);
                        var ranged = entManager.TryGetComponent<NPCRangedCombatComponent>(scavengerUid, out var rangedComponent)
                            ? $"{rangedComponent.Status}"
                            : "no ranged";
                        log.AppendLine($"+{tick} {scavengerUid}: at {transformSystem.GetWorldPosition(scavengerUid)}, " +
                            $"branches {(htnComponent.Plan == null ? "none" : string.Join(",", htnComponent.Plan.BranchTraversalRecord))}, " +
                            $"{ranged}, awaiting {entManager.System<KsNpcFireTurnSystem>().IsAwaitingTurn(scavengerUid)}, shot [{string.Join(",", shot)}]");
                    }
                }
            });
        }

        if (!fireTurns)
        {
            // Long enough for a refused one to have gone; neither should have, and both should have fired.
            for (var tick = 0; tick < 300 && !shot.All(hasShot => hasShot); tick += 5)
            {
                await Pair.RunTicksSync(5);
                await Server.WaitPost(Sample);
            }
        }

        Assert.That(shot.Any(hasShot => hasShot), $"a scavenger should have fired:\n{log}");

        if (fireTurns)
        {
            // Later the turn may change hands (a reload lets it lapse) and the other take cover in its turn: only the first counts.
            Assert.That(firstHider, Is.GreaterThanOrEqualTo(0), $"the scavenger without a turn should get out of sight, not stand there:\n{log}");
            Assert.That(otherHadFired, $"the first to hide should be the one without the turn, while the other fires:\n{log}");
        }
        else
        {
            Assert.That(hidden.Any(isHidden => isHidden), Is.False, $"without fire turns neither should leave the hostile's sight:\n{log}");
            Assert.That(shot.All(hasShot => hasShot), $"without fire turns both should fire:\n{log}");
        }
    }

    private async Task<(EntityUid[] Shooters, EntityUid[] Guns, EntityUid Target)> SpawnSquad(IEntityManager entManager,
        EntityUid gridUid,
        string[] prototypes)
    {
        var shooters = new EntityUid[prototypes.Length];
        var guns = new EntityUid[prototypes.Length];
        EntityUid targetUid = default;

        await Pair.Server.WaitPost(() =>
        {
            targetUid = SpawnAt(entManager, NanoTrasenMob, gridUid, 5, 0);
            entManager.System<SharedGodmodeSystem>().EnableGodmode(targetUid);
            var handsSystem = entManager.System<SharedHandsSystem>();
            var transformSystem = entManager.System<SharedTransformSystem>();

            for (var i = 0; i < prototypes.Length; i++)
            {
                // Side by side, each with a clear line past the others.
                var shooterUid = SpawnAt(entManager, prototypes[i], gridUid, 0, (i - 1) * 2);
                handsSystem.AddHand(shooterUid, "right", HandLocation.Right);
                var gunUid = entManager.SpawnEntity(_gun, entManager.GetComponent<TransformComponent>(shooterUid).Coordinates);
                Assert.That(handsSystem.TryPickup(shooterUid, gunUid, "right"));

                var bearing = (transformSystem.GetWorldPosition(targetUid) - transformSystem.GetWorldPosition(shooterUid)).ToWorldAngle();
                transformSystem.SetWorldRotation(shooterUid, bearing);
                entManager.EnsureComponent<NPCRangedCombatComponent>(shooterUid).Target = targetUid;

                shooters[i] = shooterUid;
                guns[i] = gunUid;
            }
        });

        return (shooters, guns, targetUid);
    }

    private static List<int> FiringIndices(IEntityManager entManager, EntityUid[] guns, int[] startAmmo)
    {
        var firing = new List<int>();
        for (var i = 0; i < guns.Length; i++)
        {
            if (AmmoCount(entManager, guns[i]) < startAmmo[i])
                firing.Add(i);
        }

        return firing;
    }

    private static int ScavengerAmmo(IEntityManager entManager, EntityUid scavengerUid)
    {
        return entManager.System<SharedGunSystem>().TryGetGun(scavengerUid, out var gun) ? AmmoCount(entManager, gun.Owner) : 0;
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
