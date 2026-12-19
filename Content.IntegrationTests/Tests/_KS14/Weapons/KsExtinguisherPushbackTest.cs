#nullable enable
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Gravity;
using Content.Shared._KS14.Weapons.Ranged;
using Content.Shared.Gravity;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     A fire extinguisher pushes whoever fires it while they float, and the small grid they stand on when they don't,
///         as the spray it replaced did. Shots go through the request a real client sends.
/// </summary>
[TestOf(typeof(KsGunPushbackComponent))]
public sealed class KsExtinguisherPushbackTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman"; // hands, to hold and fire the extinguisher

    private static readonly EntProtoId Extinguisher = "FireExtinguisher";

    /// <summary>
    ///     The test map's grid has no gravity, so the player floats. One shot toward +X gives them the component's impulse
    ///         toward -X, not a gun's usual recoil.
    /// </summary>
    [Test]
    public async Task PushesTheFloatingUserBack()
    {
        var gunNetEntity = await PlaceInHands(Extinguisher); // and takes its safety off
        await RunSeconds(2f); // the pickup cooldown

        Assert.That(SEntMan.System<GravitySystem>().IsWeightless(SPlayer), Is.True, "The player doesn't float on the test grid.");

        var expectedImpulse = SEntMan.GetComponent<KsGunPushbackComponent>(SEntMan.GetEntity(gunNetEntity)).UserImpulse;
        var gridVelocityBefore = GridVelocity();
        await Fire(gunNetEntity, requests: 1);

        var playerPhysics = SEntMan.GetComponent<PhysicsComponent>(SPlayer);
        var playerMomentum = playerPhysics.LinearVelocity * playerPhysics.Mass;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(playerMomentum.X, Is.EqualTo(-expectedImpulse).Within(expectedImpulse * 0.15f),
                $"One shot didn't push the floating player back by the extinguisher's impulse: momentum {playerMomentum}.");
            Assert.That(GridVelocity(), Is.EqualTo(gridVelocityBefore), "Firing while floating pushed the grid, not the player.");
        }
    }

    /// <summary>
    ///     With gravity on, the player stands, and firing toward +X pushes the small grid they stand on toward -X.
    /// </summary>
    [Test]
    public async Task PushesTheSmallGridItsUserStandsOn()
    {
        await Server.WaitPost(() =>
        {
            var gravityComponent = SEntMan.EnsureComponent<GravityComponent>(MapData.Grid.Owner);
            SEntMan.System<GravitySystem>().EnableGravity(MapData.Grid.Owner, gravityComponent);
        });

        var gunNetEntity = await PlaceInHands(Extinguisher);
        await RunSeconds(2f);

        Assert.That(SEntMan.System<GravitySystem>().IsWeightless(SPlayer), Is.False, "The player floats on a grid with gravity.");

        await Fire(gunNetEntity, requests: 8);

        var gridVelocity = GridVelocity();
        Assert.That(gridVelocity.X, Is.LessThan(-0.1f), $"Firing didn't push the grid back: velocity {gridVelocity}.");
    }

    private Vector2 GridVelocity()
    {
        return SEntMan.GetComponent<PhysicsComponent>(MapData.Grid.Owner).LinearVelocity;
    }

    /// <summary>
    ///     Fires toward +X, sending the request <paramref name="requests"/> times two ticks apart, as a held mouse button
    ///         re-sends it. One request is one shot.
    /// </summary>
    private async Task Fire(NetEntity gunNetEntity, int requests)
    {
        var targetCoordinates = SEntMan.GetNetCoordinates(new EntityCoordinates(MapData.Grid.Owner, new Vector2(10.5f, 0.5f)));
        for (var i = 0; i < requests; i++)
        {
            await Client.WaitPost(() =>
            {
                CEntMan.RaisePredictiveEvent(new RequestShootEvent
                {
                    Gun = gunNetEntity,
                    Coordinates = targetCoordinates,
                });
            });
            await RunTicks(2);
        }

        await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(new RequestStopShootEvent { Gun = gunNetEntity }));
        await RunTicks(1);
    }
}
