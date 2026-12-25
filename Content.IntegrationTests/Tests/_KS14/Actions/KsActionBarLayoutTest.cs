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
public sealed class KsActionBarLayoutTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string ActionA = "KsActionBarLayoutTestActionA";
    private const string ActionB = "KsActionBarLayoutTestActionB";
    private const string ActionC = "KsActionBarLayoutTestActionC";
    private const string ActionD = "KsActionBarLayoutTestActionD";
    private const string GhostActionA = "KsActionBarLayoutTestGhostActionA";
    private const string GhostActionB = "KsActionBarLayoutTestGhostActionB";
    private const string Gap = "gap";

    /// <summary>
    ///     Before an action in a saved layout: it is off the bar.
    /// </summary>
    private const string TakenOff = "-";

    /// <summary>
    ///     A folder, or the back entry of an open one: neither has a prototype.
    /// </summary>
    private const string Folder = "folder";

    private readonly EntProtoId _body = "KsActionBarLayoutTestBody";
    private readonly EntProtoId _item = "KsActionBarLayoutTestItem";

    // The priorities are the order a bar with no saved layout has.
    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  id: KsActionBarLayoutTestBody
  components:
  - type: Actions

- type: entity
  id: KsActionBarLayoutTestItem

- type: entity
  abstract: true
  id: KsActionBarLayoutTestActionBase
  components:
  - type: Action

- type: entity
  parent: KsActionBarLayoutTestActionBase
  id: {ActionA}
  components:
  - type: Action
    priority: 1

- type: entity
  parent: KsActionBarLayoutTestActionBase
  id: {ActionB}
  components:
  - type: Action
    priority: 2

- type: entity
  parent: KsActionBarLayoutTestActionBase
  id: {ActionC}
  components:
  - type: Action
    priority: 3

- type: entity
  parent: KsActionBarLayoutTestActionBase
  id: {ActionD}
  components:
  - type: Action
    priority: 4

- type: entity
  parent: KsActionBarLayoutTestActionBase
  id: {GhostActionA}
  components:
  - type: Action
    priority: 1

- type: entity
  parent: KsActionBarLayoutTestActionBase
  id: {GhostActionB}
  components:
  - type: Action
    priority: 2
";

    [TearDown]
    public async Task DeleteLayout()
    {
        await Client.WaitPost(() =>
            Client.ResolveDependency<IResourceManager>().UserData.Delete(KsActionBarLayoutStore.LayoutPath));
    }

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
    ///     Two of the same item: with one's action off the bar, losing that item leaves the other's where it is.
    /// </summary>
    [Test]
    public async Task TwinsActionStaysWhenTheOtherItemGoes()
    {
        await StartWithLayout(ActionB);

        var bodyUid = await PossessWith(ActionB);
        for (var item = 0; item < 2; item++)
        {
            await Server.WaitPost(() =>
            {
                var itemUid = SEntMan.SpawnEntity(_item, MapCoordinates.Nullspace);
                EntityUid? actionUid = null;
                Server.System<SharedActionsSystem>().AddAction(bodyUid, ref actionUid, ActionA, itemUid);
            });
            await RunTicksSync(5);
        }

        await AssertBar("precondition: both items' actions are on the bar", ActionB, ActionA, ActionA);

        // The first of them, whose identity the other must not take over.
        var offUid = await GetActionInSlot(1);
        await TakeOffBar(ActionA);
        await AssertBar("precondition: only the other's is left", ActionB, ActionA);

        await Server.WaitPost(() => Server.System<SharedActionsSystem>().RemoveAction(bodyUid, offUid));
        await RunTicksSync(5);
        await AssertBar("the action of the item still held left the bar", ActionB, ActionA);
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
    ///     An empty slot made while an action isn't held stays, and stays where it is, when that action comes back.
    /// </summary>
    [Test]
    public async Task EmptySlotStaysWithWhatIsHeld()
    {
        await StartWithLayout(ActionA, ActionC, Gap, ActionB);

        // C and its gap go, then a change saves the bar without them.
        await PossessWith(ActionA, ActionB, ActionD);
        await TakeOffBar(ActionD);
        await AssertBar("an action that isn't held should take its empty slot along", ActionA, ActionB);

        await PossessWith(ActionA, ActionB, ActionC, ActionD);
        await AssertBar("the action should bring its empty slot back", ActionA, ActionC, Gap, ActionB);
    }

    /// <summary>
    ///     Puts the game's own screen up, whose bar this is, with the layout saved from before.
    /// </summary>
    /// <param name="slots">Actions, or several split by commas for a folder.</param>
    private async Task StartWithLayout(params string[] slots)
    {
        var configuration = new KsActionBarConfiguration();
        foreach (var slot in slots)
        {
            if (slot == Gap)
            {
                configuration.Entries.Add(new KsActionBarConfigurationEntry());
                continue;
            }

            if (slot.StartsWith(TakenOff))
            {
                configuration.KnownActions.Add(new KsSavedActionIdentity { ActionPrototype = slot[TakenOff.Length..] });
                continue;
            }

            var members = slot.Split(',').Select(action => new KsSavedActionIdentity { ActionPrototype = action }).ToList();
            configuration.Entries.Add(members.Count > 1
                ? new KsActionBarConfigurationEntry { Folder = members }
                : new KsActionBarConfigurationEntry { Action = members[0] });
            configuration.KnownActions.AddRange(members);
        }

        await Client.WaitPost(() =>
        {
            using var writer = Client.ResolveDependency<IResourceManager>().UserData
                .OpenWriteText(KsActionBarLayoutStore.LayoutPath);
            writer.Write(KsActionBarConfigurationJson.Serialize(configuration));
        });
        await Client.WaitPost(() => Client.ResolveDependency<IStateManager>().RequestStateChange<GameplayState>());
        await RunTicksSync(5);
    }

    /// <summary>
    ///     Puts the player in a new body holding these actions.
    /// </summary>
    private async Task<EntityUid> PossessWith(params string[] actions)
    {
        var bodyUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            bodyUid = SEntMan.SpawnEntity(_body, MapCoordinates.Nullspace);
            foreach (var action in actions)
            {
                Server.System<SharedActionsSystem>().AddAction(bodyUid, action);
            }

            Server.PlayerMan.SetAttachedEntity(Pair.Player!, bodyUid);
        });
        await RunTicksSync(10);
        return bodyUid;
    }

    private async Task Gain(EntityUid bodyUid, string action)
    {
        await Server.WaitPost(() => Server.System<SharedActionsSystem>().AddAction(bodyUid, action));
        await RunTicksSync(5);
    }

    private async Task Lose(EntityUid bodyUid, string action)
    {
        await Server.WaitPost(() =>
        {
            var actionsSystem = Server.System<SharedActionsSystem>();
            var actionUid = actionsSystem.GetActions(bodyUid)
                .First(held => SEntMan.GetComponent<MetaDataComponent>(held).EntityPrototype?.ID == action)
                .Owner;
            actionsSystem.RemoveAction(bodyUid, actionUid);
        });
        await RunTicksSync(5);
    }

    /// <summary>
    ///     The server's entity for the action in a slot.
    /// </summary>
    private async Task<EntityUid> GetActionInSlot(int slot)
    {
        var actionUid = EntityUid.Invalid;
        await Client.WaitPost(() => actionUid = GetButtons().ElementAt(slot).Action!.Value.Owner);
        return Pair.ToServerUid(actionUid);
    }

    /// <summary>
    ///     Uses a slot as its hotkey does.
    /// </summary>
    private async Task PressSlot(int slot)
    {
        await Client.WaitPost(() =>
        {
            var controller = Client.ResolveDependency<IUserInterfaceManager>().GetUIController<ActionUIController>();
            var trigger = typeof(ActionUIController).GetMethod("TriggerAction", BindingFlags.Instance | BindingFlags.NonPublic);
            trigger!.Invoke(controller, new object[] { slot });
        });
        await RunTicksSync(2);
    }

    /// <summary>
    ///     Right-clicks the action's button, which takes it off the bar.
    /// </summary>
    private async Task TakeOffBar(string action)
    {
        await Client.WaitPost(() =>
        {
            var button = GetButtons().First(button => GetSlot(button) == action);
            var pressed = typeof(Control).GetField(nameof(Control.OnKeyBindDown), BindingFlags.Instance | BindingFlags.NonPublic);
            ((Action<GUIBoundKeyEventArgs>)pressed!.GetValue(button)!).Invoke(new GUIBoundKeyEventArgs(
                EngineKeyFunctions.UIRightClick, BoundKeyState.Down, default, false, default, default));
        });
        await RunTicksSync(5); // the layout is saved at the end of a frame
    }

    private async Task AssertBar(string message, params string[] slots)
    {
        await Client.WaitAssertion(() =>
        {
            var shown = GetButtons().Select(GetSlot).ToList();
            while (shown.Count > 0 && shown[^1] == Gap)
                shown.RemoveAt(shown.Count - 1);

            Assert.That(shown, Is.EqualTo(slots), message);
        });
    }

    private IEnumerable<ActionButton> GetButtons()
    {
        var actionsBar = Client.ResolveDependency<IUserInterfaceManager>().GetActiveUIWidget<ActionsBar>();
        return actionsBar.ActionsContainer.GetButtons();
    }

    private string GetSlot(ActionButton button)
    {
        return button.Action is { } action
            ? CEntMan.GetComponent<MetaDataComponent>(action).EntityPrototype?.ID ?? Folder
            : Gap;
    }
}
