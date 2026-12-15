#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Server._KS14.Projectiles;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Projectiles;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics.Events;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.CrewVehicle;

/// <summary>
///     A lag-compensation ghost whose real target the round would not collide with (a friendly whose shots pass) is not a
///         collision for the look ahead, so it does not use up the hits a step allows, and what is behind the ghosts in
///         the same step is still found.
/// </summary>
[TestOf(typeof(LagCompProjectileSystem))]
public sealed class KsCrewVehicleLagCompGhostHitsTest : KsCrewVehicleGunnerTestBase
{
    private readonly EntProtoId _rifle = "KsCrewVehicleLagCompGhostHitsTestRifle";

    [TestPrototypes]
    private const string Prototypes = @"
# Fast enough that one step reaches past every mob lined up for the test.
- type: entity
  parent: KsCrewVehicleLagCompTestRealRoundRifle
  id: KsCrewVehicleLagCompGhostHitsTestRifle
  categories: [ HideSpawnMenu ]
  components:
  - type: Gun
    fireRate: 4
    minAngle: 0
    maxAngle: 0
    projectileSpeed: 400
    selectedMode: SemiAuto
    availableModes:
    - SemiAuto
    soundGunshot:
      path: /Audio/Weapons/Guns/Gunshots/pistol.ogg
";

    /// <summary>How many mobs the round passes: more than a step allows hits.</summary>
    private const int Passers = 6;

    private const float FirstDistance = 2f;

    private const float Spacing = 0.8f;

    [Test]
    public async Task GhostsOfMobsTheRoundPassesDoNotUseUpTheStepsHits()
    {
        await SetCombatMode(true);
        var gun = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            gun = SEntMan.SpawnAtPosition(_rifle, SComp<TransformComponent>(SPlayer).Coordinates);
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(SPlayer, gun), "precondition: holding the rifle");
        });
        await RunTicks(TickRate);

        var origin = Vector2.Zero;
        var forward = new Vector2(0f, -1f);
        var target = EntityUid.Invalid;
        var roundUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            origin = WorldPosition(SPlayer);

            for (var i = 0; i < Passers; i++)
            {
                var passer = SEntMan.SpawnAtPosition(Human,
                    Transform.ToCoordinates(MapData.Grid.Owner, new MapCoordinates(origin + forward * (FirstDistance + i * Spacing), MapId)));
                SEntMan.AddComponent<KsCrewVehicleLagCompGhostHitsTestPassComponent>(passer);
            }

            // The one behind them all, in the same step, that the round is to reach: not compensated, so a direct hit.
            target = SEntMan.SpawnAtPosition(Human,
                Transform.ToCoordinates(MapData.Grid.Owner, new MapCoordinates(origin + forward * (FirstDistance + Passers * Spacing), MapId)));
            SEntMan.RemoveComponent<Content.Server.Movement.Components.LagCompensationComponent>(target);
            SEntMan.AddComponent<KsCrewVehicleGunnerTestHitRecorderComponent>(target);

            var before = Rounds(gun).Select(round => round.Owner).ToHashSet();
            var shot = ShotAt(gun, OutsideAt(WorldPosition(target)));
            shot.Target = SEntMan.GetNetEntity(target);
            ReceiveFrom(ServerSession, shot);

            var fired = Rounds(gun).Where(round => !before.Contains(round.Owner)).ToList();
            Assert.That(fired, Has.Count.EqualTo(1), "precondition: one round fired");
            roundUid = fired[0].Owner;
            SEntMan.System<LagCompProjectileSystem>().CompensateProjectile(roundUid, SPlayer, TimeSpan.FromMilliseconds(100));
            Assert.That(SEntMan.GetComponent<LagCompensatingProjectileComponent>(roundUid).Ghosts, Has.Count.GreaterThanOrEqualTo(Passers),
                "precondition: every passer has a ghost on the round's way");
        });

        var hit = false;
        for (var tick = 0; tick < TickRate && !hit; tick++)
        {
            await RunTicks(1);
            await Server.WaitPost(() => hit = SComp<KsCrewVehicleGunnerTestHitRecorderComponent>(target).Hits.Any(recorded => recorded.Origin == SPlayer));
        }

        Assert.That(hit, "the round should reach what is behind the ghosts of the mobs it passes, in the same step");
    }
}

/// <summary>
///     The mob's shots-pass rule, for the test: no round collides with it.
/// </summary>
[RegisterComponent]
public sealed partial class KsCrewVehicleLagCompGhostHitsTestPassComponent : Component;

public sealed partial class KsCrewVehicleLagCompGhostHitsTestPassSystem : EntitySystem
{
    [SubscribeLocalEvent]
    private void OnPreventCollide(Entity<KsCrewVehicleLagCompGhostHitsTestPassComponent> entity, ref PreventCollideEvent args)
    {
        if (HasComp<ProjectileComponent>(args.OtherEntity))
            args.Cancelled = true;
    }
}
