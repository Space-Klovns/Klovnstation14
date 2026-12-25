#nullable enable
using System.IO;
using System.Reflection;
using Content.Client._KS14.Actions;
using Content.Client.Actions;
using Content.Client.Interaction;
using Content.Client.UserInterface.Systems.Actions;
using Content.Client.UserInterface.Systems.Actions.Controls;
using Content.IntegrationTests.Fixtures.Attributes;
using Robust.Shared.Analyzers;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.Log;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests._KS14.Actions;

/// <summary>
///     The action bar when what the player does and what they hold change together, and when the layout file can't be read.
/// </summary>
[TestFixture]
[TestOf(typeof(ActionUIController))]
public sealed class KsActionBarUpdateTest : KsActionBarTestBase
{
    private static readonly FieldInfo StoreField = GetControllerField("_layoutStore");

    private object? _originalStore;

    [TearDown]
    public async Task RestoreStore()
    {
        if (_originalStore == null)
            return;

        await Client.WaitPost(() => StoreField.SetValue(GetController(), _originalStore));
        _originalStore = null;
    }

    /// <summary>
    ///     Taking an action off the bar counts though it is lost in the same frame: it stays off when it is back.
    /// </summary>
    [Test]
    public async Task EditIsSavedBeforeALossInTheSameFrame()
    {
        await StartWithLayout(ActionA, ActionB, ActionC);
        var bodyUid = await PossessWith(ActionA, ActionB, ActionC);

        var edited = false;
        void OnRemoved(EntityUid actionUid)
        {
            RightClick(ActionC);
            edited = true;
        }

        // Raised as the server's state comes in, ahead of the end of that frame.
        await Client.WaitPost(() => Client.System<ActionsSystem>().OnActionRemoved += OnRemoved);
        await Lose(bodyUid, ActionC);
        await Client.WaitPost(() => Client.System<ActionsSystem>().OnActionRemoved -= OnRemoved);
        Assert.That(edited, Is.True, "precondition: the bar was changed as the action went");

        await Gain(bodyUid, ActionC);
        await AssertBar("the action was taken off the bar, and should stay off", ActionA, ActionB);
    }

    /// <summary>
    ///     An action gained while another is dragged waits for the drop, which is then of the action that was picked up.
    /// </summary>
    [Test]
    public async Task ActionGainedInMidDragDoesNotChangeWhatIsDropped()
    {
        await StartWithLayout(ActionC, ActionA, ActionB);
        var bodyUid = await PossessWith(ActionA, ActionB);
        await AssertBar("precondition: only what is held is on the bar", ActionA, ActionB);

        await Client.WaitPost(() =>
        {
            var dragHelper = (DragDropHelper<ActionButton>)GetControllerField("_menuDragHelper").GetValue(GetController())!;
            dragHelper.MouseDown(GetButton(ActionA));
            // The headless mouse never leaves the dead zone.
            dragHelper.GetType().GetMethod("StartDragging", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(dragHelper, null);
            Assert.That(GetController().IsDragging, Is.True, "precondition: dragging");
        });
        await Gain(bodyUid, ActionC);

        // Off the bar, which takes what is dragged off it.
        await Client.WaitPost(() => InvokeController("DragAction"));
        await RunTicksSync(5);
        await AssertBar("the drop should take the dragged action, and the one gained go to its place", ActionC, ActionB);
    }

    /// <summary>
    ///     A file that can't be read just as the player joins is read again, and the bar put together from it, rather than
    ///         replaced with the bar that was made without it.
    /// </summary>
    [Test]
    public async Task LayoutUnreadableForAMomentIsStillUsed()
    {
        var userData = await UseFailingUserData();
        await StartWithLayout(ActionC, Gap, ActionA, TakenOff + ActionB);

        userData.ReadsToFail = 1;
        await PossessWith(ActionA, ActionB, ActionC);
        Assert.That(userData.ReadsToFail, Is.Zero, "precondition: the file couldn't be read");
        await AssertBar("the saved layout should be put back once it can be read", ActionC, Gap, ActionA);

        await PossessWith(ActionA, ActionB, ActionC);
        await AssertBar("the saved layout should still be in the file", ActionC, Gap, ActionA);
    }

    /// <summary>
    ///     A file that stays unreadable isn't written over, however the bar changes, and is used once it can be read.
    /// </summary>
    [Test]
    public async Task LayoutThatStaysUnreadableIsNotWrittenOver()
    {
        var userData = await UseFailingUserData();
        await StartWithLayout(ActionC, Gap, ActionA, TakenOff + ActionB);
        var saved = await ReadLayout();

        userData.ReadsToFail = int.MaxValue;
        var bodyUid = await PossessWith(ActionA, ActionB, ActionC);
        await AssertBar("precondition: a bar made without the file", ActionA, ActionB, ActionC);
        await TakeOffBar(ActionA);
        await AssertBar("the bar should still work", ActionB, ActionC);
        Assert.That(await ReadLayout(), Is.EqualTo(saved), "the file that couldn't be read was written over");

        userData.ReadsToFail = 0;
        await Gain(bodyUid, ActionD);
        await AssertBar("the saved layout should be put back at the next change", ActionC, Gap, ActionA, ActionD);
    }

    /// <summary>
    ///     An unsaved action is not written to the file, and stays after what is gained
    ///         later, so that it moves no other hotkey.
    /// </summary>
    [Test]
    public async Task UnsavedActionIsNotSavedAndStaysLast()
    {
        await StartWithLayout(ActionA);
        var bodyUid = await PossessWith(ActionA, UnsavedAction);
        await Gain(bodyUid, ActionB);
        await AssertBar("an action gained later should go before the unsaved one", ActionA, ActionB, UnsavedAction);
        Assert.That(await ReadLayout(), Does.Not.Contain(UnsavedAction), "an unsaved action was written to the file");
    }

    private async Task<string> ReadLayout()
    {
        var layout = string.Empty;
        await Client.WaitPost(() => layout = Client.ResolveDependency<IResourceManager>().UserData.ReadAllText(KsActionBarLayoutStore.LayoutPath));
        return layout;
    }

    private async Task<FailingUserData> UseFailingUserData()
    {
        // Each failed read is a warning, which would fail the test.
        await OverrideCVar(Side.Client, RTCVars.FailureLogLevel, LogLevel.Error);

        FailingUserData? failing = null;
        await Client.WaitPost(() =>
        {
            var userData = DispatchProxy.Create<IWritableDirProvider, FailingUserData>();
            failing = (FailingUserData)userData;
            failing.Inner = Client.ResolveDependency<IResourceManager>().UserData;

            var sawmill = Client.ResolveDependency<ILogManager>().GetSawmill("ks.test.action_bar");
            _originalStore = StoreField.GetValue(GetController());
            StoreField.SetValue(GetController(), new KsActionBarLayoutStore(userData, sawmill));
        });
        return failing!;
    }

    /// <summary>
    ///     The client's user data, with reads that can fail as they do on a file another program has locked.
    /// </summary>
    [Virtual]
    public class FailingUserData : DispatchProxy
    {
        public IWritableDirProvider Inner = default!;
        public int ReadsToFail;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (ReadsToFail > 0 && targetMethod!.Name == nameof(IWritableDirProvider.Open) && args!.Contains(FileAccess.Read))
            {
                ReadsToFail--;
                throw new IOException("The test has this file locked.");
            }

            return targetMethod!.Invoke(Inner, args);
        }
    }
}
