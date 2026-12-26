#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Content.Client._KS14.Actions;
using Content.Client.Gameplay;
using Content.Client.UserInterface.Systems.Actions;
using Content.Client.UserInterface.Systems.Actions.Controls;
using Content.Client.UserInterface.Systems.Actions.Widgets;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.CCVar;
using Content.Shared.Actions;
using Robust.Client.State;
using Robust.Client.UserInterface;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Actions;

/// <summary>
///     The saved action bar layout, on the real bar: what it keeps for actions that aren't held while it is saved
///         (<see cref="KsActionBarLayoutMerger"/>), and for empty slots.
/// </summary>
[TestFixture]
[TestOf(typeof(KsActionBarLayoutMerger))]
public sealed class KsActionBarLayoutTest : KsActionBarTestBase
{
    /// <summary>
    ///     Changing the bar as a ghost saves it with only the ghost's actions held. The body's layout, its empty slot
    ///         included, is there again on the next body, and never shows on the ghost's bar.
    /// </summary>
    [Test]
    public async Task ChangingAGhostsBarKeepsTheBodysLayout()
    {
        await StartWithLayout(ActionC, Gap, ActionA, ActionB);

        await PossessWith(ActionA, ActionB, ActionC);
        await AssertBar("the saved layout should be put back", ActionC, Gap, ActionA, ActionB);

        await PossessWith(GhostActionA, GhostActionB);
        await AssertBar("a ghost's bar should hold no gaps for the body's actions", GhostActionA, GhostActionB);
        await TakeOffBar(GhostActionA);
        await AssertBar("the ghost's action should be off the bar", GhostActionB);

        await PossessWith(ActionA, ActionB, ActionC);
        await AssertBar("the body's layout should outlive a change to the ghost's", ActionC, Gap, ActionA, ActionB);

        await PossessWith(GhostActionA, GhostActionB);
        await AssertBar("the ghost's own change should have been kept too", GhostActionB);
    }

    /// <summary>
    ///     Changing the bar saves its empty slots, so what comes after them stays on its key, and is drawn there
    ///         though the bar has more slots than there are actions held.
    /// </summary>
    [Test]
    public async Task ChangingTheBarKeepsItsEmptySlots()
    {
        await StartWithLayout(ActionC, Gap, Gap, ActionA, ActionB);

        await PossessWith(ActionA, ActionB, ActionC);
        await AssertBar("the saved layout should be put back", ActionC, Gap, Gap, ActionA, ActionB);
        await TakeOffBar(ActionB);

        await PossessWith(ActionA, ActionB, ActionC);
        await AssertBar("the empty slots should be saved, and the action taken off should stay off", ActionC, Gap, Gap, ActionA);
    }

    /// <summary>
    ///     Putting an item away, changing the bar and picking the item up again puts its action back where it was, in
    ///         the same body.
    /// </summary>
    [Test]
    public async Task ActionTakenAwayGoesBackToItsPlaceAfterAChange()
    {
        await StartWithLayout(ActionC, ActionA, ActionB, ActionD);

        var bodyUid = await PossessWith(ActionA, ActionB, ActionC, ActionD);
        await Lose(bodyUid, ActionA);
        await AssertBar("an action that isn't held should leave no empty slot", ActionC, ActionB, ActionD);

        await TakeOffBar(ActionD);
        await Gain(bodyUid, ActionA);
        await AssertBar("the action should be back in its place", ActionC, ActionA, ActionB);
    }

    /// <summary>
    ///     Two of the same item: with one's action off the bar, losing that item leaves the other's where it is, and
    ///         the other goes back there when it is picked up again.
    /// </summary>
    [Test]
    public async Task TwinsActionStaysWhenTheOtherItemGoes()
    {
        await StartWithLayout(ActionB);

        var bodyUid = await PossessWith(ActionB);
        await GainFromItem(bodyUid, ActionA);
        await GainFromItem(bodyUid, ActionA);
        await AssertBar("precondition: both items' actions are on the bar", ActionB, ActionA, ActionA);

        // The first of them, whose identity the other must not take over.
        var offUid = await GetActionInSlot(1);
        await TakeOffBar(ActionA);
        await AssertBar("precondition: only the other's is left", ActionB, ActionA);

        await Server.WaitPost(() => Server.System<SharedActionsSystem>().RemoveAction(bodyUid, offUid));
        await RunTicksSync(5);
        await AssertBar("the action of the item still held left the bar", ActionB, ActionA);

        await Lose(bodyUid, ActionA);
        await AssertBar("precondition: neither item is held", ActionB);
        await GainFromItem(bodyUid, ActionA);
        await AssertBar("the action of the item picked up again wasn't put back", ActionB, ActionA);
    }

    /// <summary>
    ///     Actions no layout knows yet go to the end in the order they are gained, whatever their priorities, and are
    ///         saved there.
    /// </summary>
    [Test]
    public async Task NewActionsKeepTheKeysTheyGot()
    {
        await StartWithLayout(ActionB);

        var bodyUid = await PossessWith(ActionB);
        await Gain(bodyUid, ActionD);
        await Gain(bodyUid, ActionA);
        await AssertBar("a new action should go to the end", ActionB, ActionD, ActionA);

        await PossessWith(ActionA, ActionB, ActionD);
        await AssertBar("the places of the new actions should have been saved", ActionB, ActionD, ActionA);
    }

    /// <summary>
    ///     An open folder stays open while actions come and go around it and in it.
    /// </summary>
    [Test]
    public async Task OpenFolderStaysOpen()
    {
        await OverrideCVar(Side.Client, KsCCVars.ActionFoldersEnabled, true);
        await StartWithLayout($"{ActionA},{ActionB}", ActionC);

        var bodyUid = await PossessWith(ActionA, ActionB, ActionC);
        await AssertBar("precondition: the folder is there", Folder, ActionC);
        await PressSlot(0);
        await AssertBar("precondition: the folder is open", Folder, ActionA, ActionB);

        await Gain(bodyUid, ActionD);
        await Lose(bodyUid, ActionC);
        await AssertBar("the folder closed when other actions came and went", Folder, ActionA, ActionB);

        await Lose(bodyUid, ActionA);
        await AssertBar("a lost action should leave the open folder", Folder, ActionB);
        await Gain(bodyUid, ActionA);
        await AssertBar("a gained action should go back into the open folder", Folder, ActionA, ActionB);

        await PressSlot(0);
        await AssertBar("the bar under the folder should have followed", Folder, ActionD);

        await PressSlot(0);
        await Lose(bodyUid, ActionA);
        await Lose(bodyUid, ActionB);
        await AssertBar("a folder should go with its last action", ActionD);
    }

    /// <summary>
    ///     An action in two slots stays in both when another is gained, and gets both back.
    /// </summary>
    [Test]
    public async Task ActionInTwoSlotsStaysInBoth()
    {
        // The bar draws no more slots than there are actions held, so one of them has to be off it.
        await StartWithLayout(ActionA, ActionA, ActionB, TakenOff + ActionC);

        var bodyUid = await PossessWith(ActionA, ActionB, ActionC);
        await AssertBar("the action should be put back in both slots", ActionA, ActionA, ActionB);

        await Gain(bodyUid, ActionD);
        await AssertBar("gaining another action should change neither", ActionA, ActionA, ActionB, ActionD);

        await Lose(bodyUid, ActionA);
        await AssertBar("a lost action should leave both slots", ActionB, ActionD);
        await Gain(bodyUid, ActionA);
        await AssertBar("the action should be back in both slots", ActionA, ActionA, ActionB, ActionD);
    }

    /// <summary>
    ///     An empty slot made while an action isn't held stays with what is before it. It doesn't become part of the place
    ///         of the action that isn't held, and close.
    /// </summary>
    [Test]
    public async Task EmptySlotStaysWithWhatIsHeld()
    {
        await OverrideCVar(Side.Client, KsCCVars.ActionFoldersEnabled, true);
        await StartWithLayout(ActionA, ActionD, ActionC, ActionB);

        await PossessWith(ActionA, ActionB, ActionC);
        await AssertBar("precondition: D leaves no empty slot", ActionA, ActionC, ActionB);
        await Client.WaitAssertion(() =>
            Assert.That(InvokeController("TryCreateActionFolder", GetButton(ActionC), GetButton(ActionB)), Is.True));
        await RunTicksSync(5);
        await AssertBar("precondition: C leaves an empty slot for the folder", ActionA, Gap, Folder);

        await PossessWith(ActionA, ActionB, ActionC);
        await AssertBar("the empty slot should have been saved as one of what is held", ActionA, Gap, Folder);

        await PossessWith(ActionA, ActionB, ActionC, ActionD);
        await AssertBar("the action should come back after the empty slot", ActionA, Gap, ActionD, Folder);
    }
}
