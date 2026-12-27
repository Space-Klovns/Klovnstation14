#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Gibbing;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory.VirtualItem;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Gibbing;

/// <summary>
///     What flies off a gibbed body.
/// </summary>
[TestFixture]
public sealed class KsGibletsTest : GameTest
{
    private static readonly EntProtoId Human = "MobHuman";
    private readonly EntProtoId _gun = "KsTestGibletsGun";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: BaseItem
  id: KsTestGibletsGun
";

    /// <summary>
    ///     The stand-in that fills the second hand of a wielded item has no body to throw. The item itself does fly off.
    /// </summary>
    [Test]
    public async Task HeldItemFliesOffWithoutItsVirtualItem()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var mobUid = SEntMan.SpawnEntity(Human, testMap.GridCoords);
            var gunUid = SEntMan.SpawnEntity(_gun, testMap.GridCoords);
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(mobUid, gunUid, checkActionBlocker: false));
            Assert.That(SEntMan.System<SharedVirtualItemSystem>().TrySpawnVirtualItemInHand(gunUid, mobUid));

            var giblets = SEntMan.System<GibbingSystem>().Gib(mobUid);

            Assert.That(giblets, Does.Contain(gunUid), "the held item stayed behind");
            Assert.That(giblets.Where(SEntMan.HasComponent<VirtualItemComponent>), Is.Empty, "a virtual item was thrown");
        });
    }
}
