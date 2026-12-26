#nullable enable
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._Trauma.Throwing;
using Content.Shared.Throwing;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Throwing;

/// <summary>
///     A client runs the physics of a thrown item ahead of the server only if it is its own throw, or nobody's. Anyone
///         else's, predicted, showed the client's whole lead further along than where it was thrown from.
/// </summary>
[TestOf(typeof(PredictedThrownItemComponent))]
public sealed class KsThrownItemPredictionTest : InteractionTest
{
    private readonly EntProtoId _item = "KsThrownItemPredictionTestItem";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsThrownItemPredictionTestItem
  components:
  - type: Item
  - type: Physics
    bodyType: Dynamic
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.1
        density: 5
        mask:
        - ItemMask
";

    [Test]
    public async Task OnlyItsOwnThrowsArePredicted()
    {
        EntityUid ownUid = default, othersUid = default, nobodysUid = default, otherUid = default;
        await Server.WaitPost(() =>
        {
            otherUid = SEntMan.SpawnEntity(null, new MapCoordinates(new Vector2(0f, 20f), MapData.MapId));
            ownUid = Throw(new Vector2(10f, 20f), SPlayer);
            othersUid = Throw(new Vector2(15f, 20f), otherUid);
            nobodysUid = Throw(new Vector2(20f, 20f), null);
        });
        await RunTicks(5);

        await AssertPredicted(ownUid, true, "the client's own throw");
        await AssertPredicted(nobodysUid, true, "a throw by nobody");
        await AssertPredicted(othersUid, false, "someone else's throw");

        // Knocked away in flight, it is thrown again without having landed.
        await Server.WaitPost(() => Throw(ownUid, otherUid));
        await RunTicks(5);
        await AssertPredicted(ownUid, false, "the client's own throw, thrown on by someone else in flight");
    }

    private EntityUid Throw(Vector2 position, EntityUid? throwerUid)
    {
        var itemUid = SEntMan.SpawnEntity(_item, new MapCoordinates(position, MapData.MapId));
        Throw(itemUid, throwerUid);
        return itemUid;
    }

    /// <summary>
    ///     Slowly enough to be in flight for the whole test.
    /// </summary>
    private void Throw(EntityUid itemUid, EntityUid? throwerUid)
        => SEntMan.System<ThrowingSystem>().TryThrow(itemUid, new Vector2(0f, 6f), baseThrowSpeed: 2f, user: throwerUid);

    private async Task AssertPredicted(EntityUid itemUid, bool predicted, string what)
    {
        var clientUid = ToClient(itemUid);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.HasComponent<ThrownItemComponent>(clientUid), $"precondition: {what} is still in flight");
            Assert.That(CEntMan.GetComponent<PhysicsComponent>(clientUid).Predict, Is.EqualTo(predicted), $"whether the client predicts {what}");
        });
    }
}
