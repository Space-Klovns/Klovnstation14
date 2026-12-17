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
///     Refusing the strip button to the user of an old body, and the helpers that press it.
/// </summary>
public sealed partial class KsRaidOwnershipTest
{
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
}
