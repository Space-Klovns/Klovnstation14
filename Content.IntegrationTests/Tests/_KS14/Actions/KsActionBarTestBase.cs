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
///     The real action bar in the game's own screen, over a layout file a test writes.
/// </summary>
public abstract class KsActionBarTestBase : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const BindingFlags PrivateMember = BindingFlags.Instance | BindingFlags.NonPublic;

    protected const string ActionA = "KsActionBarLayoutTestActionA";
    protected const string ActionB = "KsActionBarLayoutTestActionB";
    protected const string ActionC = "KsActionBarLayoutTestActionC";
    protected const string ActionD = "KsActionBarLayoutTestActionD";
    protected const string GhostActionA = "KsActionBarLayoutTestGhostActionA";
    protected const string GhostActionB = "KsActionBarLayoutTestGhostActionB";
    protected const string UnsavedAction = "KsActionBarLayoutTestUnsavedAction";
    protected const string Gap = "gap";

    /// <summary>
    ///     Before an action in a saved layout: it is off the bar.
    /// </summary>
    protected const string TakenOff = "-";

    /// <summary>
    ///     A folder, or the back entry of an open one: neither has a prototype.
    /// </summary>
    protected const string Folder = "folder";

    protected readonly EntProtoId Body = "KsActionBarLayoutTestBody";
    protected readonly EntProtoId Item = "KsActionBarLayoutTestItem";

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

- type: entity
  parent: KsActionBarLayoutTestActionBase
  id: {UnsavedAction}
  components:
  - type: Action
  - type: KsActionBarUnsaved
";

    [TearDown]
    public async Task DeleteLayout()
    {
        await Client.WaitPost(() =>
            Client.ResolveDependency<IResourceManager>().UserData.Delete(KsActionBarLayoutStore.LayoutPath));
    }

    /// <summary>
    ///     Puts the game's own screen up, whose bar this is, with the layout saved from before.
    /// </summary>
    /// <param name="slots">Actions, or several split by commas for a folder.</param>
    protected async Task StartWithLayout(params string[] slots)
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
    protected async Task<EntityUid> PossessWith(params string[] actions)
    {
        var bodyUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            bodyUid = SEntMan.SpawnEntity(Body, MapCoordinates.Nullspace);
            foreach (var action in actions)
            {
                Server.System<SharedActionsSystem>().AddAction(bodyUid, action);
            }

            Server.PlayerMan.SetAttachedEntity(Pair.Player!, bodyUid);
        });
        await RunTicksSync(10);
        return bodyUid;
    }

    protected async Task Gain(EntityUid bodyUid, string action)
    {
        await Server.WaitPost(() => Server.System<SharedActionsSystem>().AddAction(bodyUid, action));
        await RunTicksSync(5);
    }

    /// <summary>
    ///     Gains the action from an item, a new one each time.
    /// </summary>
    protected async Task<EntityUid> GainFromItem(EntityUid bodyUid, string action)
    {
        EntityUid? actionUid = null;
        await Server.WaitPost(() =>
        {
            var itemUid = SEntMan.SpawnEntity(Item, MapCoordinates.Nullspace);
            Server.System<SharedActionsSystem>().AddAction(bodyUid, ref actionUid, action, itemUid);
        });
        await RunTicksSync(5);
        return actionUid!.Value;
    }

    protected async Task Lose(EntityUid bodyUid, string action)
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
    protected async Task<EntityUid> GetActionInSlot(int slot)
    {
        var actionUid = EntityUid.Invalid;
        await Client.WaitPost(() => actionUid = GetButtons().ElementAt(slot).Action!.Value.Owner);
        return Pair.ToServerUid(actionUid);
    }

    /// <summary>
    ///     Uses a slot as its hotkey does.
    /// </summary>
    protected async Task PressSlot(int slot)
    {
        await Client.WaitPost(() => InvokeController("TriggerAction", slot));
        await RunTicksSync(2);
    }

    /// <summary>
    ///     Right-clicks the action's button, which takes it off the bar.
    /// </summary>
    protected async Task TakeOffBar(string action)
    {
        await Client.WaitPost(() => RightClick(action));
        await RunTicksSync(5); // the layout is saved at the end of a frame
    }

    protected void RightClick(string action)
    {
        var button = GetButton(action);
        var pressed = typeof(Control).GetField(nameof(Control.OnKeyBindDown), BindingFlags.Instance | BindingFlags.NonPublic);
        ((Action<GUIBoundKeyEventArgs>)pressed!.GetValue(button)!).Invoke(new GUIBoundKeyEventArgs(
            EngineKeyFunctions.UIRightClick, BoundKeyState.Down, default, false, default, default));
    }

    protected ActionUIController GetController()
    {
        return Client.ResolveDependency<IUserInterfaceManager>().GetUIController<ActionUIController>();
    }

    /// <summary>
    ///     Calls what the controller does on input that a headless client can't be given.
    /// </summary>
    protected object? InvokeController(string method, params object[] arguments)
    {
        return GetControllerMember(type => type.GetMethod(method, PrivateMember)).Invoke(GetController(), arguments);
    }

    protected static FieldInfo GetControllerField(string name)
    {
        return GetControllerMember(type => type.GetField(name, PrivateMember));
    }

    private static T GetControllerMember<T>(Func<Type, T?> find) where T : MemberInfo
    {
        return find(typeof(ActionUIController)) ?? throw new MissingMemberException("the action bar's controller has changed");
    }

    protected async Task AssertBar(string message, params string[] slots)
    {
        await Client.WaitAssertion(() =>
        {
            var shown = GetButtons().Select(GetSlot).ToList();
            while (shown.Count > 0 && shown[^1] == Gap)
                shown.RemoveAt(shown.Count - 1);

            Assert.That(shown, Is.EqualTo(slots), message);
        });
    }

    protected IEnumerable<ActionButton> GetButtons()
    {
        var actionsBar = Client.ResolveDependency<IUserInterfaceManager>().GetActiveUIWidget<ActionsBar>();
        return actionsBar.ActionsContainer.GetButtons();
    }

    protected ActionButton GetButton(string action)
    {
        return GetButtons().First(button => GetSlot(button) == action);
    }

    protected string GetSlot(ActionButton button)
    {
        return button.Action is { } action
            ? CEntMan.GetComponent<MetaDataComponent>(action).EntityPrototype?.ID ?? Folder
            : Gap;
    }
}
