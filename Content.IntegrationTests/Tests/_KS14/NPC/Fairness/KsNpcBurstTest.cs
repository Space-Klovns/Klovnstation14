#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Fairness;
using Content.Server.NPC.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Projectiles;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC.Fairness;

/// <summary>
///     Bursts (<see cref="KsNpcBurstSystem"/>): at range an NPC with burst settings fires its burst's rounds and then
///         pauses; inside the minimum range, or without settings, it keeps firing at the gun's rate.
/// </summary>
public sealed class KsNpcBurstTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly string _burstShooter = "KsBurstTestShooter";
    private readonly string _plainShooter = "KsBurstTestPlainShooter";
    private readonly string _drawShooter = "KsBurstTestDrawShooter";
    private readonly string _gun = "KsBurstTestGun";

    private const int BurstRounds = 3;
    private const double PauseSeconds = 1.5;
    private const int MinRange = 4;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsBurstTestGun
  components:
  - type: Item
  - type: Gun
    fireRate: 5
    minAngle: 0
    maxAngle: 0
    selectedMode: FullAuto
    availableModes:
    - FullAuto
  - type: BasicEntityAmmoProvider
    proto: CartridgePistol
    capacity: 200
    count: 200

- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsBurstTestPlainShooter
  components:
  - type: Hands
  - type: CombatMode
  - type: KsNpcFairness
    draw:
      time: 0.01
      surpriseFactor: 1
      behindFactor: 1
      darkFactor: 1
      maxFactor: 1
      retargetFactor: 1

- type: entity
  parent: KsBurstTestPlainShooter
  id: KsBurstTestShooter
  components:
  - type: KsNpcFairness
    burst:
      minRange: 4
      minRounds: 3
      maxRounds: 3
      minPause: 1.5
      maxPause: 1.5

# Draws its burst size and its pause from a range.
- type: entity
  parent: KsBurstTestPlainShooter
  id: KsBurstTestDrawShooter
  components:
  - type: KsNpcFairness
    burst:
      minRange: 4
      minRounds: 3
      maxRounds: 5
      minPause: 1
      maxPause: 2
";

    /// <summary>
    ///     Far away, the shots come in bursts of exactly the drawn size with the pause between; the control without settings
    ///         fires on without a break.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task TestBurstsAtRange(bool withBurst)
    {
        var shots = await Fire(withBurst ? _burstShooter : _plainShooter, MinRange * 2);
        Assert.That(shots.Count, Is.GreaterThanOrEqualTo(8), "it should be firing");

        var bursts = GroupBursts(shots);
        if (withBurst)
        {
            Assert.That(bursts.Count, Is.GreaterThanOrEqualTo(2), "it should have paused at least once");
            for (var i = 0; i < bursts.Count - 1; i++)
                Assert.That(bursts[i], Is.EqualTo(BurstRounds), $"burst {i} of {string.Join(",", bursts)}");
        }
        else
        {
            Assert.That(bursts, Has.Count.EqualTo(1), $"control fires without a pause: {string.Join(",", bursts)}");
        }
    }

    /// <summary>
    ///     Inside the minimum range the settings do nothing: it fires without a pause.
    /// </summary>
    [Test]
    public async Task TestNoBurstsUpClose()
    {
        var shots = await Fire(_burstShooter, MinRange / 2);
        Assert.That(shots.Count, Is.GreaterThanOrEqualTo(8), "it should be firing");
        Assert.That(GroupBursts(shots), Has.Count.EqualTo(1), "no pause inside the minimum range");
    }

    /// <summary>
    ///     Each burst has as many rounds as were drawn, between the least and the most, and not always the same number; each pause
    ///         lasts as long as was drawn, between the least and the most.
    /// </summary>
    [Test]
    public async Task TestBurstSizeAndPauseAreDrawnFromTheirRanges()
    {
        await Server.WaitPost(() =>
        {
            var system = Server.EntMan.System<KsNpcBurstSystem>();
            var timing = Server.ResolveDependency<IGameTiming>();
            var shooterUid = Server.EntMan.Spawn(_drawShooter);
            var fairness = Server.EntMan.GetComponent<KsNpcFairnessComponent>(shooterUid);
            var settings = fairness.Burst!;

            var sizes = new HashSet<int>();
            for (var burst = 0; burst < 40; burst++)
            {
                // The rounds of one burst: the round that leaves none left is its last, and the pause begins with it.
                var rounds = 0;
                do
                {
                    system.NoteShot(shooterUid, MinRange * 2);
                    rounds++;
                    Assert.That(rounds, Is.LessThanOrEqualTo(settings.MaxRounds), "the burst should end by its largest size");
                }
                while (fairness.BurstRoundsLeft > 0);

                Assert.That(rounds, Is.GreaterThanOrEqualTo(settings.MinRounds));
                sizes.Add(rounds);

                Assert.That(system.IsPausing(shooterUid, MinRange * 2), Is.True);
                Assert.That(fairness.BurstPausedUntil - timing.CurTime, Is.InRange(settings.MinPause, settings.MaxPause));
            }

            Assert.That(sizes, Has.Count.GreaterThan(1), "the burst size should vary");
            Server.EntMan.DeleteEntity(shooterUid);
        });
    }

    /// <summary>
    ///     A round fired from inside the minimum range ends the burst, and a burst left alone for longer than a pause is over by
    ///         itself: the next round starts a new one rather than finishing the old.
    /// </summary>
    [Test]
    public async Task TestCloseRangeAndALongGapEndABurst()
    {
        var shooterUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            shooterUid = Server.EntMan.Spawn(_burstShooter);
            var system = Server.EntMan.System<KsNpcBurstSystem>();
            var fairness = Server.EntMan.GetComponent<KsNpcFairnessComponent>(shooterUid);

            system.NoteShot(shooterUid, MinRange * 2);
            Assert.That(fairness.BurstRoundsLeft, Is.EqualTo(BurstRounds - 1));
            system.NoteShot(shooterUid, MinRange / 2);
            Assert.That(fairness.BurstRoundsLeft, Is.EqualTo(0), "a round up close ends the burst");
            Assert.That(system.IsPausing(shooterUid, MinRange / 2), Is.False);

            system.NoteShot(shooterUid, MinRange * 2);
            system.NoteShot(shooterUid, MinRange * 2);
            Assert.That(fairness.BurstRoundsLeft, Is.EqualTo(BurstRounds - 2));
        });

        await Pair.RunTicksSync((int) Server.CfgMan.GetCVar(Robust.Shared.CVars.NetTickrate) * 5);

        await Server.WaitPost(() =>
        {
            var system = Server.EntMan.System<KsNpcBurstSystem>();
            var fairness = Server.EntMan.GetComponent<KsNpcFairnessComponent>(shooterUid);
            system.NoteShot(shooterUid, MinRange * 2);
            Assert.That(fairness.BurstRoundsLeft, Is.EqualTo(BurstRounds - 1), "after a long gap the round begins a new burst");
        });
    }

    private static List<int> GroupBursts(List<TimeSpan> shots)
    {
        var bursts = new List<int> { 1 };
        for (var i = 1; i < shots.Count; i++)
        {
            if ((shots[i] - shots[i - 1]).TotalSeconds > PauseSeconds * 0.7)
                bursts.Add(1);
            else
                bursts[^1]++;
        }

        return bursts;
    }

    private async Task<List<TimeSpan>> Fire(string shooterPrototype, int distance)
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default;

        await server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-5, -5), new Vector2i(25, 5)).Owner;
            var shooterUid = SpawnAt(entManager, shooterPrototype, gridUid, 0, 0);
            var targetUid = SpawnAt(entManager, NanoTrasenMob, gridUid, distance, 0);
            entManager.System<SharedGodmodeSystem>().EnableGodmode(targetUid);
            var handsSystem = entManager.System<SharedHandsSystem>();
            handsSystem.AddHand(shooterUid, "right", HandLocation.Right);
            var gunUid = entManager.SpawnAtPosition(_gun, entManager.GetComponent<TransformComponent>(shooterUid).Coordinates);
            Assert.That(handsSystem.TryPickup(shooterUid, gunUid, "right"));
            entManager.System<SharedTransformSystem>().SetWorldRotation(shooterUid, Angle.Zero);
            entManager.EnsureComponent<NPCRangedCombatComponent>(shooterUid).Target = targetUid;
        });

        var timing = server.ResolveDependency<IGameTiming>();
        var seen = new HashSet<EntityUid>();
        var shots = new List<TimeSpan>();

        for (var tick = 0; tick < server.CfgMan.GetCVar(Robust.Shared.CVars.NetTickrate) * 9; tick++)
        {
            await Pair.RunTicksSync(1);
            await server.WaitPost(() =>
            {
                var query = entManager.AllEntityQueryEnumerator<ProjectileComponent>();
                while (query.MoveNext(out var uid, out _))
                {
                    if (seen.Add(uid))
                        shots.Add(timing.CurTime);
                }
            });
        }

        return shots;
    }
}
