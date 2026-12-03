#nullable enable
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.CrewVehicle.Gunner;
using Content.Shared._KS14.CrewVehicle.Mounts;
using Content.Shared.Clumsy;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Ranged.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Network;

namespace Content.IntegrationTests.Tests._KS14.CrewVehicle;

/// <summary>
///     What a gunner leaves behind for the next one: a trigger still held, rounds still flying. And what a clumsy gunner
///         does, which is nothing out of the way.
/// </summary>
[TestOf(typeof(KsCrewVehicleGunnerSystem))]
public sealed class KsCrewVehicleGunnerHandOverTest : KsCrewVehicleGunnerTestBase
{
    /// <summary>
    ///     A gunner who stands up with the trigger held leaves the weapon's shot counter set, which a semi-automatic or burst
    ///         weapon takes for a trigger still pulled: the next gunner's first click was eaten.
    /// </summary>
    [Test]
    public async Task StandingUpMidBurstLeavesTheTriggerReleased()
    {
        var scene = await SpawnHullAsync(Vector2.Zero, _gunnerHull);
        var weapon = EntityUid.Invalid;
        var target = NetCoordinates.Invalid;
        await Server.WaitPost(() =>
        {
            weapon = Weapon(scene.Hull);
            var range = SComp<KsCrewVehicleWeaponComponent>(weapon).MaxAimRange;
            target = OutsideAt(MuzzlePosition(weapon) + new Vector2(range * 0.5f, -range * 0.5f));
        });

        var (firstMob, firstSession) = await AddPlayerInsideAsync(scene);
        await SitAsync(scene.DriverSeat, firstMob);
        await Server.WaitPost(() => ReceiveFrom(firstSession, ShotAt(weapon, target)));
        await RunTicks(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Rounds(weapon), Has.Count.EqualTo(1), "precondition: the first gunner fired");
            Assert.That(SComp<GunComponent>(weapon).ShotCounter, Is.GreaterThan(0), "precondition: their trigger is held");
        });

        await StandAsync(firstMob);
        await Server.WaitAssertion(() =>
            Assert.That(SComp<GunComponent>(weapon).ShotCounter, Is.Zero, "standing up lets go of the trigger"));

        // Well past the fire rate, so that only the held trigger could stop the second shot.
        await RunTicks(TickRate);
        await PutInsideAsync(scene);
        await SitAsync(scene.DriverSeat);
        await SetCombatMode(true);

        var rounds = 0;
        await Server.WaitPost(() => rounds = RoundsLeft(weapon));
        await RequestShotAsync(weapon, target);
        await Server.WaitAssertion(() =>
            Assert.That(RoundsLeft(weapon), Is.EqualTo(rounds - 1), "the next gunner's first click fires"));
    }

    /// <summary>
    ///     A round pays the gunner who fired it however many others have sat down since, and whether or not they fire.
    /// </summary>
    [Test]
    public async Task RoundInFlightPaysItsGunnerNotWhoSitsThereNow()
    {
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

        // The next gunner sits down with the round still flying, and fires nothing.
        await StandAsync(firstMob);
        await PutInsideAsync(scene);
        await SitAsync(scene.DriverSeat);

        List<(EntityUid? Origin, NetUserId? Recipient)> hits = default!;
        for (var tick = 0; tick < TickRate * 10; tick++)
        {
            await RunTicks(1);
            var landed = false;
            await Server.WaitPost(() =>
            {
                hits = SComp<KsCrewVehicleGunnerTestHitRecorderComponent>(target).Hits;
                landed = hits.Count >= 1;
            });
            if (landed)
                break;
        }

        var firstUserId = firstSession.UserId;
        await Server.WaitAssertion(() =>
        {
            Assert.That(hits, Has.Count.EqualTo(1), "precondition: the round landed");
            Assert.That(hits[0].Recipient, Is.EqualTo(firstUserId), "it pays whoever fired it, not whoever sits there now");
        });
    }

    /// <summary>
    ///     A mounted weapon is not in its gunner's hands, so there is nothing for a clumsy one to fumble: it fires as for
    ///         anyone, and the gunner is neither stunned nor knocked down. (A hand-held gun in clumsy hands backfires; a mech's, being
    ///         fired as the mech, doesn't.)
    /// </summary>
    [Test]
    public async Task ClumsyGunnerFiresAMountedGunAsAnyoneWould()
    {
        var (_, weapon) = await SeatGunnerAsync();
        await Server.WaitPost(() =>
        {
            var clumsyComponent = SEntMan.EnsureComponent<ClumsyComponent>(SPlayer);
            clumsyComponent.ClumsyGuns = true;
            clumsyComponent.ClumsyDefaultCheck = 1f;
        });

        var rounds = 0;
        var target = Vector2.Zero;
        await Server.WaitPost(() =>
        {
            Assert.That(SEntMan.HasComponent<StunnedComponent>(SPlayer), Is.False, "precondition: the gunner is on their feet");
            rounds = RoundsLeft(weapon);
            var range = SComp<KsCrewVehicleWeaponComponent>(weapon).MaxAimRange;
            target = MuzzlePosition(weapon) + new Vector2(range * 0.5f, -range * 0.5f);
        });

        await RequestShotAsync(weapon, OutsideAt(target));
        await Server.WaitAssertion(() =>
        {
            Assert.That(RoundsLeft(weapon), Is.EqualTo(rounds - 1), "a clumsy gunner's shot isn't called off");
            Assert.That(SEntMan.HasComponent<StunnedComponent>(SPlayer), Is.False, "nor does it stun them");
            Assert.That(SEntMan.HasComponent<KnockedDownComponent>(SPlayer), Is.False, "or knock them down");
        });
    }
}
