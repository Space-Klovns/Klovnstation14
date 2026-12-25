#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Content.Client._KS14.Actions;
using Content.Client.Gameplay;
using Content.Client.UserInterface.Systems.Actions.Controls;
using Content.Client.UserInterface.Systems.Actions.Widgets;
using Content.IntegrationTests.Fixtures;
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

    private readonly EntProtoId _body = "KsActionBarLayoutTestBody";

    // The priorities are the order a bar with no saved layout has.
    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  id: KsActionBarLayoutTestBody
  components:
  - type: Actions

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
        await Server.WaitPost(() =>
        {
            var actionsSystem = Server.System<SharedActionsSystem>();
            var actionUid = actionsSystem.GetActions(bodyUid)
                .First(action => SEntMan.GetComponent<MetaDataComponent>(action).EntityPrototype?.ID == ActionA)
                .Owner;
            actionsSystem.RemoveAction(bodyUid, actionUid);
        });
        await RunTicksSync(5);
        await AssertBar("an action that isn't held should leave no empty slot", ActionC, ActionB, ActionD);

        await TakeOffBar(ActionD);
        await Server.WaitPost(() => Server.System<SharedActionsSystem>().AddAction(bodyUid, ActionA));
        await RunTicksSync(5);
        await AssertBar("the action should be back in its place", ActionC, ActionA, ActionB);
    }

    /// <summary>
    ///     Puts the game's own screen up, whose bar this is, with the layout saved from before.
    /// </summary>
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

            var identity = new KsSavedActionIdentity { ActionPrototype = slot };
            configuration.Entries.Add(new KsActionBarConfigurationEntry { Action = identity });
            configuration.KnownActions.Add(identity);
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
            ? CEntMan.GetComponent<MetaDataComponent>(action).EntityPrototype!.ID
            : Gap;
    }
}
