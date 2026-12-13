#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared.ActionBlocker;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Strip.Components;
using Robust.Shared;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     A player's next body can't take back what an earlier body of theirs held, wore or carried. Two bodies of one
///         player (<c>A1</c>, <c>A2</c>) and a body of another player (<c>B</c>).
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidOwnershipSystem))]
public sealed class KsRaidOwnershipTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string JumpsuitSlot = "jumpsuit";

    private readonly EntProtoId _itemPrototype = "KsTestOwnershipItem";
    private readonly EntProtoId _bagPrototype = "KsTestOwnershipBag";
    private static readonly EntProtoId HumanPrototype = "MobHuman";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestOwnershipItem
  parent: BaseItem
  components:
  - type: Item
    size: Tiny
  - type: Clothing
    slots: [ innerclothing ]

- type: entity
  id: KsTestOwnershipBag
  parent: BaseItem
  components:
  - type: Item
    size: Large
  - type: Storage
    grid:
    - 0,0,3,3
    maxItemSize: Huge
  - type: ContainerContainer
    containers:
      storagebase: !type:Container
        ents: []
";

    private EntityUid _a1;
    private EntityUid _a2;
    private EntityUid _b;

    private async Task SpawnBodies(bool assignOwners = true)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            _a1 = SSpawnAtPosition(HumanPrototype, map.GridCoords);
            _a2 = SSpawnAtPosition(HumanPrototype, map.GridCoords);
            _b = SSpawnAtPosition(HumanPrototype, map.GridCoords);

            if (assignOwners)
                AssignOwners();

            // The test map has no air, and the strip waits are long: the living bodies must outlast them.
            SEntMan.System<SharedGodmodeSystem>().EnableGodmode(_a2);
            SEntMan.System<SharedGodmodeSystem>().EnableGodmode(_b);
        });
    }

    private void AssignOwners()
    {
        var ownership = SEntMan.System<KsRaidOwnershipSystem>();
        var userU = new NetUserId(Guid.NewGuid());
        var userV = new NetUserId(Guid.NewGuid());
        ownership.SetOwner(_a1, userU);
        ownership.SetOwner(_a2, userU);
        ownership.SetOwner(_b, userV);
    }

    private void Kill(EntityUid mobUid)
    {
        SEntMan.System<MobStateSystem>().ChangeMobState(mobUid, MobState.Dead);
    }

    [Test]
    public async Task SameUserCannotUnequipOldBody()
    {
        await SpawnBodies();
        await Server.WaitAssertion(() =>
        {
            var inventory = SEntMan.System<InventorySystem>();
            var item = SSpawnAtPosition(_itemPrototype, At(_a1));
            Assert.That(inventory.TryEquip(_a1, item, JumpsuitSlot, silent: true, force: true));
            Kill(_a1);

            Assert.That(inventory.CanUnequip(_a2, _a1, JumpsuitSlot, out var reason), Is.False,
                "The same player's new body could take its old body's clothes.");
            Assert.That(reason, Is.EqualTo(SEntMan.GetComponent<KsRaidBodyComponent>(_a1).RefuseStripText.Id));
            Assert.That(inventory.CanUnequip(_b, _a1, JumpsuitSlot, out reason), Is.True,
                "Another player was refused too: " + reason);
        });
    }

    /// <summary>
    ///     The slot button is also refused by the unequip check, so the hand button, which has no other check, is the one
    ///         that pins the strip menu's own refusal.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task SameUserStripButtonIsRefused(bool fromHand)
    {
        await SpawnBodies();
        EntityUid item = default;
        string slotOrHand = JumpsuitSlot;
        var seconds = 0f;
        await Server.WaitAssertion(() =>
        {
            var inventory = SEntMan.System<InventorySystem>();
            var hands = SEntMan.System<SharedHandsSystem>();
            item = SSpawnAtPosition(_itemPrototype, At(_a1));
            if (fromHand)
            {
                SEntMan.System<SharedGodmodeSystem>().EnableGodmode(_a1);
                Assert.That(hands.TryPickup(_a1, item));
                slotOrHand = SEntMan.GetComponent<HandsComponent>(_a1).ActiveHandId!;
                seconds = (float)SEntMan.GetComponent<StrippableComponent>(_a1).HandStripDelay.TotalSeconds;
            }
            else
            {
                Assert.That(inventory.TryEquip(_a1, item, JumpsuitSlot, silent: true, force: true));
                Kill(_a1);
                Assert.That(inventory.TryGetSlot(_a1, JumpsuitSlot, out var slot));
                seconds = (float)slot!.StripTime.TotalSeconds;
            }
        });

        var ticks = (int)(10 * seconds * Server.CfgMan.GetCVar(CVars.NetTickrate)) + 20;

        // Refused for the same player's other body: the item stays through ten times the strip delay.
        await PressStripButton(_a2, _a1, slotOrHand, fromHand);
        await Pair.RunTicksSync(ticks);
        Assert.That(await IsStillWithTarget(_a1, item, slotOrHand, fromHand), "The strip button took the item.");

        // Control, so the refusal isn't just the menu not working: another player ends up holding it.
        await PressStripButton(_b, _a1, slotOrHand, fromHand);
        for (var i = 0; i < ticks; i++)
        {
            await Pair.RunTicksSync(1);
            if (await HeldBy(_b, item))
                break;
        }

        Assert.That(await HeldBy(_b, item), "Another player couldn't strip the body either, so the refusal proves nothing.");
    }

    private async Task<bool> IsStillWithTarget(EntityUid target, EntityUid item, string slotOrHand, bool fromHand)
    {
        var still = false;
        await Server.WaitPost(() =>
        {
            still = fromHand
                ? SEntMan.System<SharedHandsSystem>().IsHolding(target, item)
                : SEntMan.System<InventorySystem>().TryGetSlotEntity(target, slotOrHand, out var worn) && worn == item;
        });
        return still;
    }

    /// <summary>
    ///     Attaches the player to <paramref name="actor"/>, opens the strip menu on <paramref name="target"/> and presses
    ///         the button of a slot or hand from the client.
    /// </summary>
    private async Task PressStripButton(EntityUid actor, EntityUid target, string slotOrHand, bool isHand)
    {
        await Server.WaitPost(() =>
        {
            var userInterface = SEntMan.System<SharedUserInterfaceSystem>();
            userInterface.CloseUi(target, StrippingUiKey.Key);
        });
        await Pair.RunTicksSync(3);
        await Server.WaitPost(() =>
        {
            var userInterface = SEntMan.System<SharedUserInterfaceSystem>();
            // Bodies spawned together shove each other apart over a long wait, out of reach.
            SEntMan.System<SharedTransformSystem>().SetCoordinates(actor, At(target));
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, actor);
            userInterface.OpenUi(target, StrippingUiKey.Key, actor);
        });
        await Pair.RunTicksSync(5);

        await Client.WaitPost(() =>
        {
            Assert.That(CEntMan.System<SharedUserInterfaceSystem>().TryGetOpenUi(Pair.ToClientUid(target),
                    StrippingUiKey.Key, out var boundUserInterface),
                "The strip menu didn't open on the client.");
            boundUserInterface!.SendPredictedMessage(new StrippingSlotButtonPressed(slotOrHand, isHand));
        });
    }

    private async Task<bool> HeldBy(EntityUid holder, EntityUid item)
    {
        var held = false;
        await Server.WaitPost(() => held = SEntMan.System<SharedHandsSystem>().IsHolding(holder, item));
        return held;
    }

    private EntityCoordinates At(EntityUid mobUid) => SEntMan.GetComponent<TransformComponent>(mobUid).Coordinates;

    [Test]
    public async Task SameUserCannotPickUpOldBodysDrop()
    {
        await SpawnBodies();
        await Server.WaitAssertion(() =>
        {
            var hands = SEntMan.System<SharedHandsSystem>();
            var blocker = SEntMan.System<ActionBlockerSystem>();
            var item = SSpawnAtPosition(_itemPrototype, At(_a1));
            Assert.That(hands.TryPickup(_a1, item), "The setup body couldn't pick the item up.");
            Assert.That(hands.TryDrop(_a1, item, checkActionBlocker: false));
            Kill(_a1);

            // Each route is asked on its own, as another system that also refuses would hide a missing handler.
            Assert.That(blocker.CanPickup(_a2, item), Is.False, "The pickup attempt let the old body's item through.");
            Assert.That(hands.TryPickup(_a2, item, checkActionBlocker: false), Is.False,
                "The hand container took the old body's item.");
            Assert.That(hands.IsHolding(_a2, item), Is.False);

            Assert.That(hands.TryPickup(_b, item), "Another player was refused.");
        });
    }

    /// <summary>
    ///     Worn, then taken off while its wearer is alive: only the stamp from wearing it remembers.
    /// </summary>
    [Test]
    public async Task WornThenRemovedItemIsRefused()
    {
        await SpawnBodies();
        await Server.WaitAssertion(() =>
        {
            var inventory = SEntMan.System<InventorySystem>();
            var hands = SEntMan.System<SharedHandsSystem>();
            var item = SSpawnAtPosition(_itemPrototype, At(_a1));
            Assert.That(inventory.TryEquip(_a1, item, JumpsuitSlot, silent: true, force: true));
            Assert.That(inventory.TryUnequip(_a1, JumpsuitSlot, silent: true, force: true));

            Assert.That(hands.TryPickup(_a2, item), Is.False, "The new body took what the old one wore.");
            Assert.That(hands.TryPickup(_b, item), "Another player was refused.");
        });
    }

    /// <summary>
    ///     Worn from before the body was given to the player, then the body dies: only the stamp made at death remembers.
    /// </summary>
    [Test]
    public async Task ItemWornAtDeathIsRefused()
    {
        await SpawnBodies(assignOwners: false);
        await Server.WaitAssertion(() =>
        {
            var inventory = SEntMan.System<InventorySystem>();
            var hands = SEntMan.System<SharedHandsSystem>();
            var item = SSpawnAtPosition(_itemPrototype, At(_a1));
            Assert.That(inventory.TryEquip(_a1, item, JumpsuitSlot, silent: true, force: true));
            AssignOwners();
            Kill(_a1);
            Assert.That(inventory.TryUnequip(_b, _a1, JumpsuitSlot, silent: true, force: true));

            Assert.That(hands.TryPickup(_a2, item), Is.False, "The new body took what the old one died wearing.");
            Assert.That(hands.TryPickup(_b, item), "Another player was refused.");
        });
    }

    /// <summary>
    ///     No account id reaches a client, its own included, yet its client still predicts the refusal from what it is
    ///         told: which bodies are its player's, and which items one of them held. Asked again after the player moves
    ///         to a new body, since that is when a per-player answer would go stale.
    /// </summary>
    [Test]
    public async Task ClientIsSentNoAccountIdsAndStillPredictsTheRefusal()
    {
        var session = ServerSession!;
        var map = await Pair.CreateTestMap();
        EntityUid a3 = default;
        EntityUid oldBodysItem = default;
        EntityUid otherPlayersItem = default;
        EntityUid secondBodysItem = default;

        await Server.WaitPost(() =>
        {
            _a1 = SSpawnAtPosition(HumanPrototype, map.GridCoords);
            _a2 = SSpawnAtPosition(HumanPrototype, map.GridCoords);
            a3 = SSpawnAtPosition(HumanPrototype, map.GridCoords);
            _b = SSpawnAtPosition(HumanPrototype, map.GridCoords);
            foreach (var bodyUid in new[] { _a1, _a2, a3, _b })
            {
                SEntMan.System<SharedGodmodeSystem>().EnableGodmode(bodyUid);
            }

            var ownership = SEntMan.System<KsRaidOwnershipSystem>();
            ownership.SetOwner(_a1, session.UserId);
            ownership.SetOwner(_a2, session.UserId);
            ownership.SetOwner(_b, new NetUserId(Guid.NewGuid()));

            oldBodysItem = SSpawnAtPosition(_itemPrototype, map.GridCoords);
            otherPlayersItem = SSpawnAtPosition(_itemPrototype, map.GridCoords);
            secondBodysItem = SSpawnAtPosition(_itemPrototype, map.GridCoords);
            ownership.Stamp(oldBodysItem, (_a1, SEntMan.GetComponent<KsRaidBodyComponent>(_a1)));
            ownership.Stamp(otherPlayersItem, (_b, SEntMan.GetComponent<KsRaidBodyComponent>(_b)));
            ownership.Stamp(secondBodysItem, (_a2, SEntMan.GetComponent<KsRaidBodyComponent>(_a2)));

            Server.PlayerMan.SetAttachedEntity(session, _a2);
        });
        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            foreach (var bodyUid in new[] { _a1, _a2, _b })
            {
                Assert.That(CEntMan.GetComponent<KsRaidBodyComponent>(Pair.ToClientUid(bodyUid)).UserId, Is.EqualTo(default(NetUserId)),
                    "a body's account id reached the client");
            }

            foreach (var itemUid in new[] { oldBodysItem, otherPlayersItem, secondBodysItem })
            {
                Assert.That(CEntMan.GetComponent<KsRaidLastHolderComponent>(Pair.ToClientUid(itemUid)).UserId, Is.EqualTo(default(NetUserId)),
                    "an item's last holder's account id reached the client");
            }

            var hands = CEntMan.System<SharedHandsSystem>();
            var ownership = CEntMan.System<KsRaidOwnershipSystem>();
            var clientA1 = Pair.ToClientUid(_a1);
            var clientA2 = Pair.ToClientUid(_a2);
            var clientB = Pair.ToClientUid(_b);

            Assert.That(hands.CanPickupAnyHand(clientA2, Pair.ToClientUid(oldBodysItem), checkActionBlocker: false), Is.False,
                "the client doesn't predict the refusal of its old body's item");
            Assert.That(hands.CanPickupAnyHand(clientA2, Pair.ToClientUid(otherPlayersItem), checkActionBlocker: false),
                "the client predicts a refusal of another player's item");
            Assert.That(hands.CanPickupAnyHand(clientA2, Pair.ToClientUid(secondBodysItem), checkActionBlocker: false),
                "the client predicts a refusal of its own body's item");
            Assert.That(ownership.IsOtherSelf(clientA2, (clientA1, CEntMan.GetComponent<KsRaidBodyComponent>(clientA1))),
                "the client doesn't know its old body is its own");
            Assert.That(ownership.IsOtherSelf(clientA2, (clientB, CEntMan.GetComponent<KsRaidBodyComponent>(clientB))), Is.False,
                "the client takes another player's body for its own");
        });

        // A new body: nothing about the old ones is sent again, and the answers still hold for the new one.
        await Server.WaitPost(() =>
        {
            SEntMan.System<KsRaidOwnershipSystem>().SetOwner(a3, session.UserId);
            Server.PlayerMan.SetAttachedEntity(session, a3);
        });
        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            var hands = CEntMan.System<SharedHandsSystem>();
            var clientA3 = Pair.ToClientUid(a3);

            Assert.That(hands.CanPickupAnyHand(clientA3, Pair.ToClientUid(secondBodysItem), checkActionBlocker: false), Is.False,
                "after a change of body, the client doesn't predict the refusal of its previous body's item");
            Assert.That(hands.CanPickupAnyHand(clientA3, Pair.ToClientUid(otherPlayersItem), checkActionBlocker: false),
                "after a change of body, the client predicts a refusal of another player's item");
        });
    }

    [Test]
    public async Task OwnDropInSameLifeAllowed()
    {
        await SpawnBodies();
        await Server.WaitAssertion(() =>
        {
            var hands = SEntMan.System<SharedHandsSystem>();
            var item = SSpawnAtPosition(_itemPrototype, At(_a2));
            Assert.That(hands.TryPickup(_a2, item));
            Assert.That(hands.TryDrop(_a2, item, checkActionBlocker: false));
            Assert.That(hands.TryPickup(_a2, item), "A body was refused its own item.");
        });
    }

    [Test]
    public async Task ContentsOfOldBodysBagAreRefused()
    {
        await SpawnBodies();
        await Server.WaitAssertion(() =>
        {
            var hands = SEntMan.System<SharedHandsSystem>();
            var storage = SEntMan.System<SharedStorageSystem>();
            var container = SEntMan.System<SharedContainerSystem>();

            var bag = SSpawnAtPosition(_bagPrototype, At(_a1));
            var item = SSpawnAtPosition(_itemPrototype, At(_a1));
            Assert.That(hands.TryPickup(_a1, bag));
            Assert.That(storage.Insert(bag, item, out _, user: null), "Couldn't put the item in the bag.");
            Kill(_a1);
            Assert.That(container.IsEntityInContainer(item), "The item left the bag.");
            Assert.That(hands.IsHolding(_a1, bag), Is.False, "The bag stayed in the dead body's hands.");

            Assert.That(hands.TryPickup(_a2, item), Is.False, "Took the old body's bag contents.");

            // Put in after the death, so it is stamped by nothing and only sits inside what is forbidden. The hand's
            // own insert check is the one route left when the pickup attempt is skipped.
            var lateItem = SSpawnAtPosition(_itemPrototype, At(_a1));
            Assert.That(storage.Insert(bag, lateItem, out _, user: null));
            Assert.That(hands.TryPickup(_a2, lateItem, checkActionBlocker: false), Is.False,
                "An unstamped item inside the old body's bag went straight into the new body's hand.");
            Assert.That(hands.TryPickup(_b, lateItem, checkActionBlocker: false), "Another player was refused.");
            Assert.That(hands.TryDrop(_b, lateItem, checkActionBlocker: false));

            var ownBag = SSpawnAtPosition(_bagPrototype, At(_a2));
            Assert.That(hands.TryPickup(_a2, ownBag));
            Assert.That(storage.Insert(ownBag, item, out _, user: _a2), Is.False,
                "Quick-inserted the old body's bag contents into the new body's own bag.");

            var otherBag = SSpawnAtPosition(_bagPrototype, At(_b));
            Assert.That(hands.TryPickup(_b, otherBag));
            Assert.That(storage.Insert(otherBag, item, out _, user: _b), "Another player was refused.");
        });
    }
}
