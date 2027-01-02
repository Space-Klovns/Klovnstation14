#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.Burning;
using Content.Shared._KS14.CCVar;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Burning;

/// <summary>
///     A burning item with <see cref="KsItemBurningComponent.ExtinguishStacks"/> goes out only once splashes have taken
///         that many fire stacks off, rather than at the first one. An item set on fire takes that number from
///         <see cref="KsCCVars.BurningItemExtinguishStacks"/>.
/// </summary>
[TestFixture]
[TestOf(typeof(KsItemBurningSystem))]
public sealed class KsItemExtinguishStacksTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private static readonly ProtoId<ReagentPrototype> Water = "Water";
    private readonly EntProtoId _stubbornItem = "KsTestStubbornBurningItem";
    private readonly EntProtoId _plainItem = "KsTestPlainItem";

    // Far more stacks than one unit of anything takes off.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: BaseItem
  id: KsTestStubbornBurningItem
  components:
  - type: KsItemBurning
    extinguishStacks: 30

- type: entity
  parent: BaseItem
  id: KsTestPlainItem
";

    [Test]
    public async Task ItemSetOnFireTakesTheCVar()
    {
        const float stacks = 30f;
        await OverrideCVar(Side.Server, KsCCVars.BurningItemExtinguishStacks, stacks);

        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        EntityUid itemUid = default;

        await server.WaitAssertion(() =>
        {
            itemUid = server.EntMan.SpawnAtPosition(_plainItem, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            server.System<KsItemBurningSystem>().Ignite(itemUid);
            Assert.That(server.EntMan.GetComponent<KsItemBurningComponent>(itemUid).ExtinguishStacks, Is.EqualTo(stacks));
            server.System<ReactiveSystem>().ReactionEntity(itemUid, ReactionMethod.Touch, new ReagentQuantity(Water.Id, FixedPoint2.New(1)));
        });

        await Pair.RunTicksSync(2);

        await server.WaitAssertion(() =>
        {
            Assert.That(server.EntMan.HasComponent<KsItemBurningComponent>(itemUid), "one unit put out an item the cvar asks more for");
        });
    }

    [Test]
    public async Task SplashesAddUpUntilTheItemGoesOut()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        EntityUid itemUid = default;
        var unitsLeft = 0;

        void Splash(int units)
        {
            server.System<ReactiveSystem>().ReactionEntity(itemUid, ReactionMethod.Touch, new ReagentQuantity(Water.Id, FixedPoint2.New(units)));
        }

        await server.WaitAssertion(() =>
        {
            itemUid = server.EntMan.SpawnAtPosition(_stubbornItem, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            var burningComponent = server.EntMan.GetComponent<KsItemBurningComponent>(itemUid);

            var before = burningComponent.ExtinguishStacks;
            Splash(1);
            var perUnit = before - burningComponent.ExtinguishStacks;
            Assert.That(perUnit, Is.GreaterThan(0f), "water took nothing off");

            unitsLeft = (int)MathF.Ceiling(burningComponent.ExtinguishStacks / perUnit);
        });

        // Going out happens at the end of a tick.
        await Pair.RunTicksSync(2);

        await server.WaitAssertion(() =>
        {
            Assert.That(server.EntMan.HasComponent<KsItemBurningComponent>(itemUid), "one unit put out an item that asks for more");
            Splash(unitsLeft);
        });

        await Pair.RunTicksSync(2);

        await server.WaitAssertion(() =>
        {
            Assert.That(server.EntMan.HasComponent<KsItemBurningComponent>(itemUid), Is.False, "enough water left the item burning");
        });
    }
}
