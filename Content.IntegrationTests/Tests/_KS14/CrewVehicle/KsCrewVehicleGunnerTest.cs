#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Server._KS14.KillCredit;
using Content.Shared._KS14.CrewVehicle.Drive;
using Content.Shared._KS14.CrewVehicle.Gunner;
using Content.Shared._KS14.CrewVehicle.Mounts;
using Content.Shared.CombatMode.Pacification;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.CrewVehicle;

/// <summary>
///     Firing a crew vehicle's mounted weapon from a gunner seat inside, with the player's own shoot request through their
///         client. Every number comes from the test prototypes.
/// </summary>
[TestOf(typeof(KsCrewVehicleGunnerSystem))]
public sealed class KsCrewVehicleGunnerTest : KsCrewVehicleGunnerTestBase
{
    public enum Seat
    {
        Gunner,
        GunnerOutOfCombatMode,
        Passenger,
    }

    /// <summary>
    ///     The seated gunner's shot leaves the weapon's muzzle on the outside map toward where they aimed, fired as the
    ///         weapon. Not out of combat mode, and not from a seat that is not a gunner seat.
    /// </summary>
    [TestCase(Seat.Gunner)]
    [TestCase(Seat.GunnerOutOfCombatMode)]
    [TestCase(Seat.Passenger)]
    public async Task GunnerFiresFromTheMuzzle(Seat seat)
    {
        var (scene, weapon) = await SeatGunnerAsync(passenger: seat == Seat.Passenger);
        if (seat == Seat.GunnerOutOfCombatMode)
            await SetCombatMode(false);

        var muzzle = Vector2.Zero;
        var target = Vector2.Zero;
        var rounds = 0;
        var range = 0f;
        await Server.WaitPost(() =>
        {
            muzzle = MuzzlePosition(weapon);
            range = SComp<KsCrewVehicleWeaponComponent>(weapon).MaxAimRange;
            target = muzzle + new Vector2(range * 0.5f, -range * 0.5f);
            rounds = RoundsLeft(weapon);
        });

        await RequestShotAsync(weapon, OutsideAt(target));

        await Server.WaitAssertion(() =>
        {
            var fired = Rounds(weapon);
            if (seat != Seat.Gunner)
            {
                Assert.That(fired, Is.Empty, $"{seat}: nothing should be fired");
                Assert.That(RoundsLeft(weapon), Is.EqualTo(rounds), $"{seat}: no round should be used");
                return;
            }

            Assert.That(fired, Has.Count.EqualTo(1), "the gunner's request should fire one round");
            var round = fired[0];
            Assert.That(round.Comp.Shooter, Is.EqualTo(weapon), "the weapon fires its own rounds");
            Assert.That(SComp<TransformComponent>(round.Owner).MapUid, Is.EqualTo(SComp<TransformComponent>(scene.Hull).MapUid),
                "the round flies on the outside map");
            Assert.That(RoundsLeft(weapon), Is.EqualTo(rounds - 1));

            // Still on the line from the muzzle to the target, past the muzzle: it left from there.
            var aim = Vector2.Normalize(target - muzzle);
            var flown = WorldPosition(round.Owner) - muzzle;
            Assert.That(Vector2.Dot(flown, aim), Is.GreaterThan(0f), "the round flies from the muzzle toward the target");
            Assert.That(MathF.Abs(aim.X * flown.Y - aim.Y * flown.X), Is.LessThan(0.05f), "on the line from the muzzle");
            var velocity = SComp<Robust.Shared.Physics.Components.PhysicsComponent>(round.Owner).LinearVelocity;
            Assert.That(Vector2.Dot(Vector2.Normalize(velocity), aim), Is.GreaterThan(0.999f));
        });
    }

    /// <summary>
    ///     A gunner's aim point is sent relative to what the hull stands on, not to the turning gun: on both sides the
    ///         controlled gun's answer names the hull's parent as the aim frame.
    /// </summary>
    [Test]
    public async Task AimIsSentInTheHullsFrame()
    {
        var (scene, _) = await SeatGunnerAsync();
        var parentNetEntity = NetEntity.Invalid;
        await Server.WaitAssertion(() =>
        {
            var ev = new Content.Shared._KS14.Weapons.Ranged.KsGetControlledGunEvent();
            SEntMan.EventBus.RaiseLocalEvent(SPlayer, ref ev);
            var parentUid = SComp<TransformComponent>(scene.Hull).ParentUid;
            Assert.That(ev.AimFrame, Is.EqualTo(parentUid), "the server's answer aims on what the hull stands on");
            parentNetEntity = SEntMan.GetNetEntity(parentUid);
        });
        await Client.WaitAssertion(() =>
        {
            var ev = new Content.Shared._KS14.Weapons.Ranged.KsGetControlledGunEvent();
            CEntMan.EventBus.RaiseLocalEvent(CPlayer, ref ev);
            Assert.That(ev.AimFrame, Is.EqualTo(CEntMan.GetEntity(parentNetEntity)), "and so does the client's, which sends the aim");
        });
    }

    public enum Shot
    {
        Round,
        Beam,
    }

    /// <summary>
    ///     A shot aimed back across the hull leaves it untouched and hits a second hull in the way.
    /// </summary>
    [TestCase(Shot.Round)]
    [TestCase(Shot.Beam)]
    public async Task ShotsPassThroughTheirOwnHull(Shot shot)
    {
        var (scene, weapon) = await SeatGunnerAsync(shot == Shot.Beam ? _beamHull : _gunnerHull);

        // The muzzle is in front (south, at rotation 0); behind the hull, another.
        var otherHull = EntityUid.Invalid;
        var target = Vector2.Zero;
        await Server.WaitPost(() =>
        {
            var hullPosition = WorldPosition(scene.Hull);
            otherHull = SEntMan.SpawnAtPosition(HullPrototype, OriginCoordinates.Offset(new Vector2(0f, 3f)));
            target = hullPosition + new Vector2(0f, 4f);
        });
        await RunTicks(5);

        await RequestShotAsync(weapon, OutsideAt(target));

        await Server.WaitAssertion(() =>
        {
            Assert.That(Damaged(scene.Hull), Is.False,
                "a weapon's shot shouldn't hit the hull it is mounted on");
            Assert.That(Damaged(otherHull), Is.True,
                "the shot should go on through to the hull in the way");
        });
    }

    public enum Hostile
    {
        NaN,
        Infinity,
        AnotherMap,
    }

    /// <summary>
    ///     A shot request aimed at a position that is not one, or at another map (the interior's), fires nothing.
    /// </summary>
    [TestCase(Hostile.NaN)]
    [TestCase(Hostile.Infinity)]
    [TestCase(Hostile.AnotherMap)]
    public async Task HostileCoordinatesFireNothing(Hostile hostile)
    {
        var (scene, weapon) = await SeatGunnerAsync();
        var rounds = 0;
        var target = NetCoordinates.Invalid;
        await Server.WaitPost(() =>
        {
            rounds = RoundsLeft(weapon);
            var gridNetEntity = SEntMan.GetNetEntity(MapData.Grid.Owner);
            target = hostile switch
            {
                Hostile.NaN => new NetCoordinates(gridNetEntity, new Vector2(float.NaN, float.NaN)),
                Hostile.Infinity => new NetCoordinates(gridNetEntity, new Vector2(float.PositiveInfinity, 0f)),
                _ => new NetCoordinates(SEntMan.GetNetEntity(scene.InteriorGrid), new Vector2(1.5f, 1.5f)),
            };
        });

        await RequestShotAsync(weapon, target);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Rounds(weapon), Is.Empty, $"{hostile}: nothing should be fired");
            Assert.That(RoundsLeft(weapon), Is.EqualTo(rounds), $"{hostile}: no round should be used");
        });
    }

    /// <summary>
    ///     A point beyond the weapon's reach is aimed at along the same bearing, at its reach, and the shot fires; one
    ///         within reach is aimed at as it is. A point so far off that its distance overflows a float is brought in
    ///         as well, not let through.
    /// </summary>
    [Test]
    public async Task AimBeyondReachIsBroughtIn()
    {
        var (_, weapon) = await SeatGunnerAsync();
        await Server.WaitPost(() => SEntMan.AddComponent<KsCrewVehicleGunnerTestShotRecorderComponent>(weapon));
        await AssertAimedAtAsync(weapon, "half its reach", new Vector2(1f, -2f), range => range * 0.5f, inReach: true);
        await AssertAimedAtAsync(weapon, "four times its reach", new Vector2(1f, -2f), range => range * 4f, inReach: false);

        // Finite, and valid as a point, but squaring it overflows.
        const float tooFar = 1e25f;
        Assert.That(float.IsFinite(new Vector2(tooFar, 0f).Length()), Is.False, "precondition: the aim's length overflows");
        await AssertAimedAtAsync(weapon, "too far to measure", new Vector2(-1f, -2f), _ => tooFar, inReach: false);
    }

    /// <summary>
    ///     Fires one shot at a point <paramref name="distance"/> from the muzzle along <paramref name="bearing"/>, and checks where the weapon aimed it.
    /// </summary>
    private async Task AssertAimedAtAsync(EntityUid weapon, string where, Vector2 bearing, Func<float, float> distance, bool inReach)
    {
        var direction = Vector2.Normalize(bearing);
        var muzzle = Vector2.Zero;
        var range = 0f;
        HashSet<EntityUid> roundsBefore = [];
        await Server.WaitPost(() =>
        {
            muzzle = MuzzlePosition(weapon);
            range = SComp<KsCrewVehicleWeaponComponent>(weapon).MaxAimRange;
            roundsBefore = Rounds(weapon).Select(round => round.Owner).ToHashSet();
            SComp<KsCrewVehicleGunnerTestShotRecorderComponent>(weapon).AimedAt.Clear();
        });

        await RequestShotAsync(weapon, OutsideAt(muzzle + direction * distance(range)));

        await Server.WaitAssertion(() =>
        {
            Assert.That(Rounds(weapon).Count(round => !roundsBefore.Contains(round.Owner)), Is.EqualTo(1), $"aimed {where}: the shot should fire");
            var aimedAts = SComp<KsCrewVehicleGunnerTestShotRecorderComponent>(weapon).AimedAt;
            Assert.That(aimedAts, Has.Count.EqualTo(1), $"aimed {where}: one shot should be aimed");
            var expected = muzzle + direction * (inReach ? distance(range) : range);
            Assert.That((aimedAts[0] - expected).Length(), Is.LessThan(0.01f),
                $"aimed {where}: went to {aimedAts[0]}, expected {expected}: no further than {range} from the muzzle, on the same bearing");
        });

        // Well past the fire rate, so that the next shot isn't refused for coming too soon.
        await RunTicks(TickRate);
    }

    public enum GunnerState
    {
        Healthy,
        Critical,
        Pacified,
    }

    /// <summary>
    ///     A gunner who could not shoot a gun in hand does not fire the mounted one either.
    /// </summary>
    [TestCase(GunnerState.Healthy)]
    [TestCase(GunnerState.Critical)]
    [TestCase(GunnerState.Pacified)]
    public async Task IncapacitatedGunnerCannotFire(GunnerState gunner)
    {
        var (_, weapon) = await SeatGunnerAsync();
        var target = Vector2.Zero;
        await Server.WaitPost(() =>
        {
            target = MuzzlePosition(weapon) + new Vector2(0f, -2f);
            switch (gunner)
            {
                case GunnerState.Critical:
                    SEntMan.System<MobStateSystem>().ChangeMobState(SPlayer, MobState.Critical);
                    break;
                case GunnerState.Pacified:
                    SEntMan.EnsureComponent<PacifiedComponent>(SPlayer);
                    break;
            }
        });
        await RunTicks(5);

        await RequestShotAsync(weapon, OutsideAt(target));

        await Server.WaitAssertion(() =>
        {
            if (gunner == GunnerState.Healthy)
                Assert.That(Rounds(weapon), Has.Count.EqualTo(1), "a healthy gunner fires");
            else
                Assert.That(Rounds(weapon), Is.Empty, $"a {gunner} gunner shouldn't fire");
        });
    }

    /// <summary>
    ///     The gunner is paid for what the weapon's shot does, while the weapon is what did it: during the shot, and for a
    ///         round that lands after they have stood up. A weapon nobody has fired pays nobody.
    /// </summary>
    [TestCase(Shot.Round)]
    [TestCase(Shot.Beam)]
    public async Task KillCreditGoesToTheGunner(Shot shot)
    {
        var (scene, weapon) = await SeatGunnerAsync(shot == Shot.Beam ? _beamHull : _gunnerHull);

        var target = EntityUid.Invalid;
        var idleHull = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            target = SEntMan.SpawnAtPosition(HullPrototype, OriginCoordinates.Offset(new Vector2(0f, -4f)));
            SEntMan.AddComponent<KsCrewVehicleGunnerTestHitRecorderComponent>(target);
            idleHull = SEntMan.SpawnAtPosition(_gunnerHull, OriginCoordinates.Offset(new Vector2(-5f, 5f)));
        });
        await RunTicks(5);

        var targetPosition = Vector2.Zero;
        await Server.WaitPost(() => targetPosition = WorldPosition(target));
        await RequestShotAsync(weapon, OutsideAt(targetPosition));

        var gunnerUserId = ServerSession.UserId;
        await Server.WaitAssertion(() =>
        {
            var recorder = SComp<KsCrewVehicleGunnerTestHitRecorderComponent>(target);
            Assert.That(recorder.Hits, Is.Not.Empty, "precondition: the shot hit the target");
            var (origin, recipient) = recorder.Hits[0];
            Assert.That(origin, Is.EqualTo(weapon), "the weapon is what dealt the damage");
            Assert.That(recipient, Is.EqualTo(gunnerUserId), "and its gunner is paid for it");
        });

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<KsKillCreditSystem>().GetHitRecipient(Weapon(idleHull)), Is.Null, "a weapon nobody fired pays nobody"));
    }

    /// <summary>
    ///     Each round pays the gunner who fired it, even after they stood up and someone else fired the same weapon while
    ///         it was still flying; a round whose gunner is gone by the time it lands pays nobody.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task EachRoundPaysItsOwnGunner(bool firstGunnerGone)
    {
        // The player is the second gunner here, another player the first, so that the first can be deleted.
        var scene = await SpawnHullAsync(Vector2.Zero, _slowHull);
        var weapon = EntityUid.Invalid;
        var target = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            weapon = Weapon(scene.Hull);
            target = SEntMan.SpawnAtPosition(HullPrototype, OriginCoordinates.Offset(new Vector2(0f, -4f)));
            SEntMan.AddComponent<KsCrewVehicleGunnerTestHitRecorderComponent>(target);
        });
        var (firstMob, firstSession) = await AddPlayerInsideAsync(scene);
        await SitAsync(scene.DriverSeat, firstMob);

        var targetCoordinates = NetCoordinates.Invalid;
        await Server.WaitPost(() =>
        {
            targetCoordinates = OutsideAt(WorldPosition(target));
            ReceiveFrom(firstSession, ShotAt(weapon, targetCoordinates));
        });
        await RunTicks(2);
        await Server.WaitAssertion(() => Assert.That(Rounds(weapon), Has.Count.EqualTo(1), "precondition: the first gunner fired"));

        await StandAsync(firstMob);
        if (firstGunnerGone)
            await Server.WaitPost(() => SEntMan.DeleteEntity(firstMob));

        await PutInsideAsync(scene);
        await SitAsync(scene.DriverSeat);
        await SetCombatMode(true);
        await Server.WaitAssertion(() =>
            Assert.That(SComp<KsCrewVehicleGunnerTestHitRecorderComponent>(target).Hits, Is.Empty,
                "precondition: the first round is still flying with the second gunner at the weapon"));
        await Server.WaitPost(() => ReceiveFrom(ServerSession, ShotAt(weapon, targetCoordinates)));

        List<(EntityUid? Origin, NetUserId? Recipient)> hits = default!;
        for (var tick = 0; tick < TickRate * 10; tick++)
        {
            await RunTicks(1);
            var landed = false;
            await Server.WaitPost(() =>
            {
                hits = SComp<KsCrewVehicleGunnerTestHitRecorderComponent>(target).Hits;
                landed = hits.Count >= 2;
            });
            if (landed)
                break;
        }

        var firstUserId = firstSession.UserId;
        var secondUserId = ServerSession.UserId;
        await Server.WaitAssertion(() =>
        {
            Assert.That(hits, Has.Count.EqualTo(2), "precondition: both rounds landed");
            Assert.That(hits[0].Origin, Is.EqualTo(weapon));
            Assert.That(hits[0].Recipient, Is.EqualTo(firstGunnerGone ? null : firstUserId),
                firstGunnerGone ? "a round whose gunner is gone pays nobody" : "the first round pays the gunner who fired it, not the one who fired last");
            Assert.That(hits[1].Recipient, Is.EqualTo(secondUserId), "the second round pays the second gunner");
        });
    }

    /// <summary>
    ///     An interior is refused for a gunner seat on a mount the hull lacks, one that is not a view seat, and a mount two
    ///         seats name.
    /// </summary>
    [Test]
    public async Task BadGunnerSeatsAreRefused()
    {
        List<string> errors = default!;
        await Server.WaitPost(() => errors = RefusedInterior(_badGunnerHull));
        await Server.WaitAssertion(() =>
        {
            Assert.That(errors, Has.Some.Contains("'absent'"), "a seat naming a mount the hull lacks");
            Assert.That(errors, Has.Some.Contains("not also a view seat"), "a gunner seat that is not a view seat");
            Assert.That(errors, Has.Some.Contains("already"), "a mount named by two seats");
            Assert.That(errors, Has.Some.Contains("ammo port").And.Contains("'missing'"), "an ammo port on a mount the hull lacks");
        });
    }

    /// <summary>
    ///     A hull's weapons are spawned when it is map-initialised, on their mounts, and go with it; one that goes on its
    ///         own leaves its mount empty.
    /// </summary>
    [Test]
    public async Task WeaponsAreMountedAtMapInit()
    {
        await Server.WaitAssertion(() =>
        {
            var mountSystem = SEntMan.System<KsSharedCrewVehicleMountSystem>();
            var uninitialisedMap = SEntMan.System<SharedMapSystem>().CreateMap(out _, runMapInit: false);
            var waitingHull = SEntMan.SpawnAtPosition(_gunnerHull, new EntityCoordinates(uninitialisedMap, Vector2.Zero));
            Assert.That(mountSystem.TryGetWeapon(waitingHull, MountId, out _), Is.False, "nothing is mounted before map init");
            SEntMan.System<SharedMapSystem>().InitializeMap(uninitialisedMap);
            Assert.That(mountSystem.TryGetWeapon(waitingHull, MountId, out var waitingWeapon), Is.True, "mounted at map init");

            var mount = SComp<KsCrewVehicleMountsComponent>(waitingHull).Mounts[MountId];
            var weaponTransform = SComp<TransformComponent>(waitingWeapon!.Value);
            Assert.That(weaponTransform.ParentUid, Is.EqualTo(waitingHull), "a child of the hull");
            Assert.That((weaponTransform.LocalPosition - mount.Offset).Length(), Is.LessThan(0.001f), "at its mount");
            Assert.That(SComp<KsCrewVehicleWeaponComponent>(waitingWeapon.Value).Vehicle, Is.EqualTo(waitingHull));

            SEntMan.DeleteEntity(waitingWeapon.Value);
            Assert.That(SComp<KsCrewVehicleMountsComponent>(waitingHull).Weapons, Does.Not.ContainKey(MountId),
                "a weapon deleted on its own leaves its mount empty");

            var hull = SEntMan.SpawnAtPosition(_gunnerHull, OriginCoordinates.Offset(new Vector2(5f, 5f)));
            var weapon = Weapon(hull);
            SEntMan.DeleteEntity(hull);
            Assert.That(SEntMan.Deleted(weapon), Is.True, "the weapon goes with its hull");

            SEntMan.DeleteEntity(uninitialisedMap);
        });
    }

    /// <summary>
    ///     Every crew hull is on the layer lasers hit, so a beam fired at one from outside stops at it (while a weapon
    ///         mounted on it still fires through it: <see cref="ShotsPassThroughTheirOwnHull"/>).
    /// </summary>
    [Test]
    public async Task HullsAreOnTheLaserLayer()
    {
        await Server.WaitAssertion(() =>
        {
            var factory = SEntMan.ComponentFactory;
            var hulls = 0;
            foreach (var prototype in ProtoMan.EnumeratePrototypes<EntityPrototype>())
            {
                if (prototype.Abstract ||
                    !prototype.TryComp<KsCrewVehicleDriveComponent>(out _, factory) ||
                    !prototype.TryComp<FixturesComponent>(out var fixturesComponent, factory))
                    continue;

                hulls++;
                Assert.That(fixturesComponent.Fixtures.Values.Any(fixture => fixture.Hard && (fixture.CollisionLayer & (int)Content.Shared.Physics.CollisionGroup.Opaque) != 0),
                    $"{prototype.ID} has no hard fixture on the Opaque layer, so lasers would pass through it");
            }

            Assert.That(hulls, Is.GreaterThan(0), "precondition: there are hulls to check");
        });
    }
}
