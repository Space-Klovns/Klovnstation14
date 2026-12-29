#nullable enable
using Content.Client._KS14.Animations;
using Content.Client.Animations;
using Content.Client.Storage.Systems;
using Content.IntegrationTests.Fixtures;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Animations;

/// <summary>
///     A pickup animation that starts where it ends still shows a copy of the item, which is gone once it has played.
/// </summary>
[TestFixture]
[TestOf(typeof(KsPickupAnimationSystem))]
public sealed class KsPickupAnimationTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    /// <summary>
    ///     Longer than the copy's flight and fade.
    /// </summary>
    private const int AnimationTicks = 45;

    private readonly EntProtoId _item = "KsTestPickupItem";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestPickupItem
  components:
  - type: Sprite
";

    [Test]
    public async Task PickupOnTheSpotShowsACopyThatGoesAway()
    {
        var testMap = await Pair.CreateTestMap();
        var coordinates = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
        EntityUid itemUid = default;

        await Server.WaitPost(() => itemUid = SEntMan.SpawnAtPosition(_item, coordinates));
        await Pair.RunTicksSync(5);

        var copiesBefore = 0;
        await Client.WaitAssertion(() =>
        {
            var clientCoordinates = new EntityCoordinates(ToClientUid(testMap.Grid.Owner), coordinates.Position);
            copiesBefore = CEntMan.Count<EntityPickupAnimationComponent>();

            CEntMan.System<StorageSystem>().PickupAnimation(ToClientUid(itemUid), clientCoordinates, clientCoordinates, Angle.Zero);

            Assert.That(CEntMan.Count<EntityPickupAnimationComponent>(), Is.EqualTo(copiesBefore + 1),
                "a pickup that goes nowhere showed nothing");
        });

        await Pair.RunTicksSync(AnimationTicks);

        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.Count<EntityPickupAnimationComponent>(), Is.EqualTo(copiesBefore),
                "the copy outlived its animation"));
    }
}
