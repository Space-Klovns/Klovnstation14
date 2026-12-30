#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Fairness;
using Content.Server._KS14.NPC.Meters;
using Content.Server.NPC.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC.Fairness;

/// <summary>
///     Human aim mistakes (<see cref="KsNpcAimSystem"/>): the spread of a burst's first shots and its settling, the late
///         picture of a target's velocity, point blank, and the suppression spread, on the error model's own outputs; and
///         shots actually fired, early against late. An NPC without aim settings, or without the component, aims as ever.
/// </summary>
public sealed class KsNpcAimTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly string _aimShooter = "KsAimTestShooter";
    private readonly string _plainShooter = "KsAimTestPlainShooter";
    private readonly string _noAimShooter = "KsAimTestNoAimShooter";
    private readonly string _pinnedShooter = "KsAimTestPinnedShooter";
    private readonly string _meter = "KsAimTestSuppressed";
    private readonly string _gun = "KsAimTestGun";

    private const double FirstSpreadDegrees = 40;
    private const double SettleSeconds = 1.5;
    private const double SuppressedDegrees = 12;
    private const double TrackLagSeconds = 0.5;

    [TestPrototypes]
    private const string Prototypes = @"
- type: npcMeter
  id: KsAimTestSuppressed
  max: 100
  decayPerSecond: 0

# Fires real bullets (a laser would be a hitscan or a bolt that is gone before it can be measured), dead straight.
- type: entity
  id: KsAimTestGun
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
    proto: CartridgePistol
    capacity: 60
    count: 60

- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsAimTestPlainShooter
  components:
  - type: Hands
  - type: CombatMode

- type: entity
  parent: KsAimTestPlainShooter
  id: KsAimTestNoAimShooter
  components:
  - type: KsNpcFairness

- type: entity
  parent: KsAimTestPlainShooter
  id: KsAimTestShooter
  components:
  - type: KsNpcFairness
    draw:
      time: 0.01
      surpriseFactor: 1
      behindFactor: 1
      darkFactor: 1
      maxFactor: 1
      retargetFactor: 1
    aim:
      firstShotSpread: 40
      settleTime: 1.5
      burstGap: 0.8
      trackLag: 0.5
      suppressedSpread: 12

- type: entity
  parent: KsAimTestShooter
  id: KsAimTestPinnedShooter
  components:
  - type: NpcPinnable
    meter: KsAimTestSuppressed
";

    // The error model's outputs

    /// <summary>
    ///     What <see cref="KsNpcAimSystem"/> works out for a shot, asked directly: how wide the spread is through a burst and
    ///         under fire, and where a shot goes within it.
    /// </summary>
    [Test]
    public async Task TestSpreadOfAShot()
    {
        var (entManager, gridUid) = await SetUpOpenGrid();
        await Pair.Server.WaitAssertion(() =>
        {
            AssertSpreadSettlesWithContinuousFire(entManager, gridUid);
            AssertSuppressionWidensSpread(entManager, gridUid);
            AssertShotsRollWithinSpreadAndPointBlankIsTrue(entManager, gridUid);
        });
    }

    /// <summary>
    ///     The spread is the first shot spread at the start of a burst, half of it half way through the settle time, and
    ///         none from then on. Without aim settings it is none.
    /// </summary>
    private void AssertSpreadSettlesWithContinuousFire(IEntityManager entManager, EntityUid gridUid)
    {
        var aimSystem = entManager.System<KsNpcAimSystem>();
        var shooterUid = SpawnAt(entManager, _aimShooter, gridUid, 0, 0);
        var noAimUid = SpawnAt(entManager, _noAimShooter, gridUid, 0, 0);
        var shooter = (shooterUid, entManager.GetComponent<KsNpcFairnessComponent>(shooterUid));
        var noAim = (noAimUid, entManager.GetComponent<KsNpcFairnessComponent>(noAimUid));
        var settle = TimeSpan.FromSeconds(SettleSeconds);

        Assert.That(aimSystem.GetSpread(shooter, TimeSpan.Zero).Degrees, Is.EqualTo(FirstSpreadDegrees).Within(1e-6), "the spread of a burst's first shot");
        Assert.That(aimSystem.GetSpread(shooter, settle / 2).Degrees, Is.EqualTo(FirstSpreadDegrees / 2).Within(1e-6), "the spread half way through settling");
        Assert.That(aimSystem.GetSpread(shooter, settle).Degrees, Is.EqualTo(0).Within(1e-6), "the spread once settled");
        Assert.That(aimSystem.GetSpread(shooter, settle * 3).Degrees, Is.EqualTo(0).Within(1e-6), "the spread long after settling");
        Assert.That(aimSystem.GetSpread(noAim, TimeSpan.Zero), Is.EqualTo(Angle.Zero), "no aim block, no error");
    }

    /// <summary>
    ///     Being shot at (the pinnable meter) widens the spread in proportion, even once the burst has settled; without the
    ///         meter's component it adds nothing.
    /// </summary>
    private void AssertSuppressionWidensSpread(IEntityManager entManager, EntityUid gridUid)
    {
        var aimSystem = entManager.System<KsNpcAimSystem>();
        var meterSystem = entManager.System<NpcMeterSystem>();
        var pinnedUid = SpawnAt(entManager, _pinnedShooter, gridUid, 0, 0);
        var calmUid = SpawnAt(entManager, _aimShooter, gridUid, 0, 0);
        var pinned = (pinnedUid, entManager.GetComponent<KsNpcFairnessComponent>(pinnedUid));
        var calm = (calmUid, entManager.GetComponent<KsNpcFairnessComponent>(calmUid));
        var settled = TimeSpan.FromSeconds(SettleSeconds * 2);

        Assert.That(aimSystem.GetSpread(pinned, settled).Degrees, Is.EqualTo(0).Within(1e-6), "not under fire");

        meterSystem.Set(pinnedUid, _meter, 50f);
        meterSystem.Set(calmUid, _meter, 50f);
        Assert.That(aimSystem.GetSpread(pinned, settled).Degrees, Is.EqualTo(SuppressedDegrees / 2).Within(1e-3), "half suppressed, settled");
        Assert.That(aimSystem.GetSpread(pinned, TimeSpan.Zero).Degrees, Is.EqualTo(FirstSpreadDegrees + SuppressedDegrees / 2).Within(1e-3), "half suppressed, first shot");
        Assert.That(aimSystem.GetSpread(calm, settled).Degrees, Is.EqualTo(0).Within(1e-6), "no NpcPinnable, no suppression");

        meterSystem.Set(pinnedUid, _meter, 100f);
        Assert.That(aimSystem.GetSpread(pinned, settled).Degrees, Is.EqualTo(SuppressedDegrees).Within(1e-3), "fully suppressed, settled");
    }

    /// <summary>
    ///     Each shot goes off by a roll within the spread, either way; at point blank the aim is true; and an NPC without
    ///         aim settings is never moved.
    /// </summary>
    private void AssertShotsRollWithinSpreadAndPointBlankIsTrue(IEntityManager entManager, EntityUid gridUid)
    {
        var aimSystem = entManager.System<KsNpcAimSystem>();
        var shooterUid = SpawnAt(entManager, _aimShooter, gridUid, 0, 0);
        var noAimUid = SpawnAt(entManager, _noAimShooter, gridUid, 0, 0);
        var plainUid = SpawnAt(entManager, _plainShooter, gridUid, 0, 0);
        var targetUid = SpawnAt(entManager, NanoTrasenMob, gridUid, 10, 0);

        var offsets = new List<double>();
        for (var shot = 1; shot <= 40; shot++)
        {
            // A different next fire time each call: a new shot, rolled afresh. The burst is held at its first shot.
            var spot = new Vector2(10, 0);
            aimSystem.ApplyAim(shooterUid, targetUid, Vector2.Zero, 10, Vector2.Zero, TimeSpan.Zero - TimeSpan.FromTicks(shot), ref spot);
            offsets.Add(spot.ToAngle().Degrees);
        }

        // The burst began at the first call, and 40 calls in one tick are all at its start.
        Assert.That(offsets.All(offset => Math.Abs(offset) <= FirstSpreadDegrees + 1e-3), "within the spread");
        Assert.That(offsets.Any(offset => offset > FirstSpreadDegrees * 0.3), "off to one side");
        Assert.That(offsets.Any(offset => offset < -FirstSpreadDegrees * 0.3), "off to the other");

        foreach (var uid in new[] { noAimUid, plainUid })
        {
            var spot = new Vector2(10, 0);
            aimSystem.ApplyAim(uid, targetUid, new Vector2(5, 0), 10, Vector2.Zero, TimeSpan.Zero, ref spot);
            Assert.That(spot, Is.EqualTo(new Vector2(10, 0)), "without aim settings the aim point is never moved");
        }

        var closeSpot = new Vector2(1, 0);
        aimSystem.ApplyAim(shooterUid, targetUid, new Vector2(0, 5), 1, Vector2.Zero, TimeSpan.Zero - TimeSpan.FromTicks(99), ref closeSpot);
        Assert.That(closeSpot, Is.EqualTo(new Vector2(1, 0)), "nobody misses across a table");
    }

    /// <summary>
    ///     The picture of a target's velocity follows the real one late: right after a strafe reverses the lead is off by the
    ///         whole change, and a few time constants on it is right again.
    /// </summary>
    [Test]
    public async Task TestReversedStrafeIsTrackedLate()
    {
        var (entManager, gridUid) = await SetUpOpenGrid();
        EntityUid shooterUid = default;
        EntityUid targetUid = default;
        await Pair.Server.WaitPost(() =>
        {
            shooterUid = SpawnAt(entManager, _aimShooter, gridUid, 0, 0);
            targetUid = SpawnAt(entManager, NanoTrasenMob, gridUid, 10, 0);
        });

        const float speed = 5f;
        var settleTicks = (int) (Pair.Server.CfgMan.GetCVar(Robust.Shared.CVars.NetTickrate) * TrackLagSeconds * 8);
        // A next fire time in the future: nothing is rolled, so the error is the lead alone.
        var neverReady = TimeSpan.MaxValue;
        float LeadError(Vector2 velocity)
        {
            var spot = new Vector2(10, 0);
            entManager.System<KsNpcAimSystem>().ApplyAim(shooterUid, targetUid, velocity, 10, Vector2.Zero, neverReady, ref spot);
            return spot.X - 10f;
        }

        var steadyError = 0f;
        for (var tick = 0; tick < settleTicks; tick++)
        {
            await Pair.Server.WaitPost(() => steadyError = LeadError(new Vector2(speed, 0)));
            await Pair.RunTicksSync(1);
        }

        Assert.That(Math.Abs(steadyError), Is.LessThan(0.1f), "a steady strafe is followed");

        var errorAfterReversal = 0f;
        await Pair.Server.WaitPost(() => errorAfterReversal = LeadError(new Vector2(-speed, 0)));
        Assert.That(errorAfterReversal, Is.GreaterThan(speed * 10f / 20f * 1.5f), "most of a reversal is missed at first");

        var settledError = 0f;
        for (var tick = 0; tick < settleTicks; tick++)
        {
            await Pair.RunTicksSync(1);
            await Pair.Server.WaitPost(() => settledError = LeadError(new Vector2(-speed, 0)));
        }

        Assert.That(Math.Abs(settledError), Is.LessThan(0.1f), "the new direction is followed in the end");
    }

    // Shots actually fired

    /// <summary>
    ///     The first shots of a burst at a still target go further off the target than the shots after the settle time; the
    ///         control (the component, no aim block) shows no such difference.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task TestFirstShotsGoWiderThanLateOnes(bool withAim)
    {
        var (entManager, gridUid) = await SetUpOpenGrid();
        EntityUid shooterUid = default;
        EntityUid gunUid = default;

        await Pair.Server.WaitPost(() =>
        {
            shooterUid = SpawnAt(entManager, withAim ? _aimShooter : _noAimShooter, gridUid, 0, 0);
            var targetUid = SpawnAt(entManager, NanoTrasenMob, gridUid, 8, 0);
            entManager.System<SharedGodmodeSystem>().EnableGodmode(targetUid);
            var handsSystem = entManager.System<SharedHandsSystem>();
            handsSystem.AddHand(shooterUid, "right", HandLocation.Right);
            gunUid = entManager.SpawnEntity(_gun, entManager.GetComponent<TransformComponent>(shooterUid).Coordinates);
            Assert.That(handsSystem.TryPickup(shooterUid, gunUid, "right"));
            entManager.System<SharedTransformSystem>().SetWorldRotation(shooterUid, Angle.Zero);
            entManager.EnsureComponent<NPCRangedCombatComponent>(shooterUid).Target = targetUid;
        });

        var timing = Pair.Server.ResolveDependency<IGameTiming>();
        var seen = new HashSet<EntityUid>();
        var shots = new List<(TimeSpan At, double Degrees)>();

        for (var tick = 0; tick < Pair.Server.CfgMan.GetCVar(Robust.Shared.CVars.NetTickrate) * 7; tick++)
        {
            await Pair.RunTicksSync(1);
            await Pair.Server.WaitPost(() =>
            {
                var query = entManager.AllEntityQueryEnumerator<ProjectileComponent, PhysicsComponent>();
                while (query.MoveNext(out var uid, out _, out var physicsComponent))
                {
                    if (seen.Add(uid) && physicsComponent.LinearVelocity != Vector2.Zero)
                        shots.Add((timing.CurTime, physicsComponent.LinearVelocity.ToAngle().Degrees));
                }
            });
        }

        var ammoEv = new GetAmmoCountEvent();
        entManager.EventBus.RaiseLocalEvent(gunUid, ref ammoEv);
        Assert.That(shots.Count, Is.GreaterThanOrEqualTo(8), $"it should be firing: {seen.Count} projectiles seen, {ammoEv.Count} ammo left");

        // The widest of the first shots, not their average: each rolls anywhere within its spread, so three small rolls
        //      in a row (an average under a tenth of the spread about one run in a hundred) would fail a working aim block.
        //      All three within a fiftieth of their spreads is about one in seventy thousand.
        var early = shots.Take(3).Max(shot => Math.Abs(shot.Degrees));
        var lateShots = shots.Where(shot => shot.At - shots[0].At > TimeSpan.FromSeconds(SettleSeconds + 0.2)).ToList();
        Assert.That(lateShots.Count, Is.GreaterThanOrEqualTo(3), "it should still be firing after the settle time");
        var late = lateShots.Max(shot => Math.Abs(shot.Degrees));
        var margin = FirstSpreadDegrees * 0.02;

        if (withAim)
            Assert.That(early, Is.GreaterThan(late + margin), $"widest first shot {early:F1} degrees off, widest late {late:F1}");
        else
            Assert.That(early, Is.LessThan(late + margin), $"control: widest first shot {early:F1} degrees off, widest late {late:F1}");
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
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-5, -5), new Vector2i(12, 5)).Owner;
        });

        return (entManager, gridUid);
    }
}
