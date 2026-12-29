#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.Client._KS14.ZLevel.Mapping;
using Content.Client.Options.UI.Tabs;
using Content.Server.Administration.Managers;
using Content.Shared._KS14.Input;
using Content.Client.Viewport;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.ZLevel;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Server.GameObjects;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.ZLevel;

/// <summary>
///     The mapper's z-level window, driven as a mapper would: opened on the map they stand on, its buttons pressed, the
///         server's answer read back in its rows. Maps are paused and not map-initialised, as when mapping.
/// </summary>
[TestFixture]
[TestOf(typeof(KsZLevelMappingWindow))]
public sealed class KsZLevelMappingWindowTest : KsZLevelTestBase
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private KsZLevelSystem ZLevels => Server.EntMan.System<KsZLevelSystem>();

    private KsZLevelMappingUIController Controller =>
        Client.ResolveDependency<IUserInterfaceManager>().GetUIController<KsZLevelMappingUIController>();

    private static void Press(BaseButton button)
    {
        var field = typeof(BaseButton).GetField("OnPressed", BindingFlags.Instance | BindingFlags.NonPublic)!;
        ((Action<BaseButton.ButtonEventArgs>?)field.GetValue(button))?.Invoke(new BaseButton.ButtonEventArgs(button, null!));
    }

    private async Task<EntityUid> StandOnNewMap()
    {
        EntityUid mapUid = default;
        await Server.WaitPost(() =>
        {
            var mapSystem = Server.EntMan.System<SharedMapSystem>();
            mapUid = mapSystem.CreateMap(out var mapId, runMapInit: false);
            mapSystem.SetPaused(mapUid, true);
            Server.EntMan.EnsureComponent<KsZLevelComponent>(mapUid);

            var playerUid = Server.EntMan.SpawnEntity(null, new MapCoordinates(Vector2.Zero, mapId));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, playerUid);
        });

        await Pair.RunTicksSync(10);
        return mapUid;
    }

    private List<EntityUid> ServerStack(EntityUid mapUid)
    {
        var members = new List<Entity<KsZLevelComponent>>();
        ZLevels.TryGetStack(mapUid, members);
        return members.Select(member => member.Owner).ToList();
    }

    private EntityUid ServerPlayerMap()
    {
        var playerUid = ServerSession!.AttachedEntity!.Value;
        return Server.EntMan.GetComponent<TransformComponent>(playerUid).MapUid!.Value;
    }

    private IReadOnlyList<KsZLevelMappingRow> Rows()
    {
        return Controller.Window!.LevelRows.Children.OfType<KsZLevelMappingRow>().ToList();
    }

    [Test]
    public async Task ButtonsReachTheServerAndRowsFollowTheStack()
    {
        var bottomUid = await StandOnNewMap();

        await Client.WaitPost(() => Controller.ToggleWindow());
        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            var rows = Rows();
            Assert.That(rows, Has.Count.EqualTo(1), "a lone map lists itself");
            Assert.That(rows[0].Level.Current, Is.True, "as where the mapper is");
            Assert.That(rows[0].DeleteButton.Disabled, Is.True, "a lone level cannot be deleted");
            Assert.That(Controller.Window!.AddAboveButton.Disabled, Is.False);
            Assert.That(Controller.TryAskSaveChoice(), Is.False, "saving a lone map asks nothing");
        });

        // Add above: the server makes the level, moves the mapper onto it, and the list grows by itself.
        await Client.WaitPost(() => Press(Controller.Window!.AddAboveButton));
        await Pair.RunTicksSync(10);

        var stack = ServerStack(bottomUid);
        Assert.That(stack, Has.Count.EqualTo(2), "the button reached the server and made a level");
        Assert.That(ServerPlayerMap(), Is.EqualTo(stack[1]), "and the mapper is on it");

        await Client.WaitAssertion(() =>
        {
            var rows = Rows();
            Assert.That(rows, Has.Count.EqualTo(2), "the window refreshed without being asked");
            Assert.That(rows[0].Level.Map, Is.EqualTo(Server.EntMan.GetNetEntity(stack[1])), "top level first");
            Assert.That(rows[0].Level.Current, Is.True);
            Assert.That(rows[1].Level.Map, Is.EqualTo(Server.EntMan.GetNetEntity(stack[0])));
            Assert.That(rows[0].UpButton.Disabled, Is.True, "nothing above the top");
            Assert.That(rows[1].DownButton.Disabled, Is.True, "nothing below the bottom");
            Assert.That(rows[1].GoButton.Disabled, Is.False);
            // The rows are laid out at their own size whatever room the list has; what shows them is the scrolling
            //      area around them, which clips to its own height.
            Assert.That(Controller.Window!.LevelRows.Parent!.Size.Y, Is.GreaterThanOrEqualTo(rows[0].Size.Y),
                "the list has room to show a row");
            Assert.That(Controller.TryAskSaveChoice(), Is.True, "saving on a level of a stack asks");
        });

        await Client.WaitPost(() => Controller.Reset());

        // Go to the bottom row, then the keys' step up goes back to the top.
        await Client.WaitPost(() => Press(Rows()[1].GoButton));
        await Pair.RunTicksSync(10);
        Assert.That(ServerPlayerMap(), Is.EqualTo(stack[0]), "Go moved the mapper to that level");

        await Client.WaitPost(() => Assert.That(Controller.StepLevel(up: true), Is.True));
        await Pair.RunTicksSync(10);
        Assert.That(ServerPlayerMap(), Is.EqualTo(stack[1]), "level up goes to the level above");

        await Client.WaitPost(() => Assert.That(Controller.StepLevel(up: false), Is.True));
        await Pair.RunTicksSync(10);
        Assert.That(ServerPlayerMap(), Is.EqualTo(stack[0]), "level down goes back");

        await Client.WaitPost(() => Assert.That(Controller.StepLevel(up: false), Is.False, "nothing below the bottom"));
        await Client.WaitPost(() => Controller.Window!.Close());
    }

    [Test]
    public async Task RowsAreNotRebuiltUnderAMapperTypingADepth()
    {
        var bottomUid = await StandOnNewMap();
        await Client.WaitPost(() => Controller.ToggleWindow());
        await Pair.RunTicksSync(5);
        await Client.WaitPost(() => Press(Controller.Window!.AddAboveButton));
        await Pair.RunTicksSync(10);

        IReadOnlyList<KsZLevelMappingRow> shownRows = [];
        await Client.WaitPost(() => shownRows = Rows());
        Assert.That(shownRows, Has.Count.EqualTo(2), "precondition: both levels are listed");

        // A z-level in no stack the mapper is on changes: nothing they see does.
        await Server.WaitPost(() =>
        {
            var otherUid = Server.EntMan.System<SharedMapSystem>().CreateMap(runMapInit: false);
            Server.EntMan.EnsureComponent<KsZLevelComponent>(otherUid);
            ZLevels.SetDepth(otherUid, 3f);
        });
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() => Assert.That(Rows(), Is.EqualTo(shownRows),
            "a change to another stack leaves the rows as they are"));

        // The mapper is typing in a depth box when their own stack changes.
        await Client.WaitPost(() => shownRows[1].DepthInput.Edit.GrabKeyboardFocus());
        await Server.WaitPost(() => ZLevels.SetDepth(bottomUid, 2.5f));
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() => Assert.That(Rows(), Is.EqualTo(shownRows),
            "the row being typed in is not rebuilt under the mapper"));

        await Client.WaitPost(() => Client.ResolveDependency<IUserInterfaceManager>().ReleaseKeyboardFocus());
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() => Assert.That(Server.EntMan.GetComponent<KsZLevelComponent>(bottomUid).Depth, Is.EqualTo(2.5f),
            "leaving the box untouched did not send its old value back"));
        await Client.WaitAssertion(() =>
        {
            Assert.That(Rows()[1].Level.Depth, Is.EqualTo(2.5f), "once they leave it, the rows catch up");
        });
        await Client.WaitPost(() => Controller.Window!.Close());
    }

    [Test]
    public async Task DeleteNeedsTwoPressesAndRemovesTheLevel()
    {
        var bottomUid = await StandOnNewMap();
        await Client.WaitPost(() => Controller.ToggleWindow());
        await Pair.RunTicksSync(5);
        await Client.WaitPost(() => Press(Controller.Window!.AddAboveButton));
        await Pair.RunTicksSync(10);

        Assert.That(ServerStack(bottomUid), Has.Count.EqualTo(2));

        await Client.WaitPost(() => Rows()[0].DeleteButton.Press());
        await Pair.RunTicksSync(10);
        Assert.That(ServerStack(bottomUid), Has.Count.EqualTo(2), "one press only arms it");

        await Client.WaitPost(() => Rows()[0].DeleteButton.Press());
        await Pair.RunTicksSync(10);
        Assert.That(ServerStack(bottomUid), Has.Count.EqualTo(1), "the second deletes the level");

        await Client.WaitAssertion(() => Assert.That(Rows(), Has.Count.EqualTo(1), "and the list follows"));
        await Client.WaitPost(() => Controller.Window!.Close());
    }

    [Test]
    public async Task GhostPreviewFollowsTheWindowAndEndsWithMapping()
    {
        var bottomUid = await StandOnNewMap();
        await Client.WaitPost(() => Controller.ToggleWindow());
        await Pair.RunTicksSync(5);
        await Client.WaitPost(() => Press(Controller.Window!.AddAboveButton));
        await Pair.RunTicksSync(10);

        var stack = ServerStack(bottomUid);
        Assert.That(stack, Has.Count.EqualTo(2));
        var bottomNetEntity = Server.EntMan.GetNetEntity(stack[0]);

        await Client.WaitAssertion(() =>
        {
            var ghostPreviewSystem = Client.System<KsZLevelGhostPreviewSystem>();
            var eyeManager = Client.ResolveDependency<IEyeManager>();
            var localUid = Client.ResolveDependency<IPlayerManager>().LocalEntity!.Value;
            var mapId = Client.EntMan.GetComponent<TransformComponent>(localUid).MapID;

            // The viewer's viewport, and one with an eye of its own on the same spot, as a camera's would be.
            var viewerEye = new Eye { Position = new MapCoordinates(Vector2.Zero, mapId) };
            eyeManager.CurrentEye = viewerEye;
            var viewerViewport = new ScalingViewport { Eye = viewerEye };
            var cameraViewport = new ScalingViewport { Eye = new Eye { Position = viewerEye.Position } };
            var levels = new List<EntityUid>();

            Assert.That(viewerViewport.KsCollectGhostLevels(levels), Is.False, "off until the mapper asks");

            Controller.Window!.GhostLevelsCheckbox.Press();

            Assert.That(ghostPreviewSystem.Enabled, Is.True, "the option reached the preview");
            Assert.That(viewerViewport.KsCollectGhostLevels(levels), Is.True, "and the viewer's viewport draws it");
            Assert.That(levels, Is.EqualTo(new[] { Client.EntMan.GetEntity(bottomNetEntity) }),
                "the level below; the top of the stack has nothing above");
            Assert.That(cameraViewport.KsCollectGhostLevels(levels), Is.False, "never another viewport");

            Controller.Reset();

            Assert.That(ghostPreviewSystem.Enabled, Is.False, "mapping ending turns it off");
            Assert.That(viewerViewport.KsCollectGhostLevels(levels), Is.False);
            Assert.That(Controller.Window!.GhostLevelsCheckbox.Checked, Is.False, "and the window shows it off");

            viewerViewport.Dispose();
            cameraViewport.Dispose();
        });
    }

    [Test]
    public async Task LevelKeysAreListedForRebindingWithoutABinding()
    {
        await Client.WaitAssertion(() =>
        {
            var loc = Client.ResolveDependency<ILocalizationManager>();
            var inputManager = Client.ResolveDependency<IInputManager>();
            var rows = Descendants(new KeyRebindTab()).OfType<Label>().Select(label => label.Text).ToList();

            Assert.That(inputManager.TryGetKeyBinding(EngineKeyFunctions.MoveUp, out _), Is.True, "precondition: the default bindings are loaded");
            foreach (var (function, name) in new[]
                     {
                         (KsKeyFunctions.MappingLevelUp, "ui-options-function-ks-mapping-level-up"),
                         (KsKeyFunctions.MappingLevelDown, "ui-options-function-ks-mapping-level-down"),
                     })
            {
                Assert.That(loc.HasString(name), Is.True, $"{name} has no text");
                Assert.That(rows, Has.One.EqualTo(loc.GetString(name)), $"the key rebind tab doesn't list {function.FunctionName}");
                Assert.That(inputManager.TryGetKeyBinding(function, out _), Is.False, $"{function.FunctionName} should come without a binding");
            }
        });
    }

    private static IEnumerable<Control> Descendants(Control control)
    {
        return control.Children.SelectMany(child => Descendants(child).Prepend(child));
    }

    [Test]
    public async Task TheCommandOpensTheWindowAndTheLevelKeysWorkInARound()
    {
        var bottomUid = await StandOnNewMap();

        // An ordinary round, not the mapping editor: the command is the way in.
        await Client.WaitPost(() => Client.ResolveDependency<IConsoleHost>().ExecuteCommand("zlevel_mappingwindow"));
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() => Assert.That(Controller.IsWindowOpen, Is.True, "the command opened the window"));

        await Client.WaitPost(() => Press(Controller.Window!.AddAboveButton));
        await Pair.RunTicksSync(10);
        var stack = ServerStack(bottomUid);
        Assert.That(stack, Has.Count.EqualTo(2), "precondition: a level was added");
        Assert.That(ServerPlayerMap(), Is.EqualTo(stack[1]), "precondition: the mapper is on the new top level");

        // The level down key, as the player's own binding would send it.
        await Client.WaitPost(() =>
        {
            var inputManager = Client.ResolveDependency<IInputManager>();
            var timing = Client.ResolveDependency<IGameTiming>();
            var function = KsKeyFunctions.MappingLevelDown;
            Assert.That(inputManager.Contexts.GetContext("common").FunctionExistsHierarchy(function), Is.True,
                "the key can be bound in a round");

            var message = new ClientFullInputCmdMessage(timing.CurTick, timing.TickFraction,
                inputManager.NetworkBindMap.KeyFunctionID(function))
            {
                State = BoundKeyState.Down,
            };
            Client.EntMan.System<Robust.Client.GameObjects.InputSystem>().HandleInputCommand(Client.ResolveDependency<IPlayerManager>().LocalSession,
                function, message);
        });
        await Pair.RunTicksSync(10);
        Assert.That(ServerPlayerMap(), Is.EqualTo(bottomUid), "the key took the mapper down a level");

        await Client.WaitPost(() => Controller.Window!.Close());
    }

    [Test]
    public async Task RowsDrawTheStackFromTheSideSpacedByDepth()
    {
        var bottomUid = await StandOnNewMap();
        await Client.WaitPost(() => Controller.ToggleWindow());
        await Pair.RunTicksSync(5);
        await Client.WaitPost(() => Press(Controller.Window!.AddAboveButton));
        await Pair.RunTicksSync(10);
        await Client.WaitPost(() => Press(Controller.Window!.AddAboveButton));
        await Pair.RunTicksSync(10);

        var stack = ServerStack(bottomUid);
        Assert.That(stack, Has.Count.EqualTo(3), "precondition: three levels");
        await Server.WaitPost(() =>
        {
            ZLevels.SetDepth(stack[0], 3f);
            ZLevels.SetDepth(stack[1], 1f);
        });
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            var window = Controller.Window!;
            var rows = Rows();
            Assert.That(rows, Has.Count.EqualTo(3));
            var (top, middle, bottom) = (rows[0], rows[1], rows[2]);

            Assert.That(bottom.Rail.Gap, Is.GreaterThan(middle.Rail.Gap),
                "a deeper level hangs further below the one above it");
            Assert.That(bottom.Rail.Gap, Is.EqualTo(middle.Rail.Gap * 3f).Within(0.01f),
                "in proportion to its depth");
            Assert.That(top.DepthInput.Visible, Is.False, "the top level has nothing above to measure from");
            Assert.That(bottom.DepthInput.Visible, Is.True);

            Assert.That(top.Rail.Node, Is.EqualTo(KsZLevelMappingRailNode.Current), "the mapper is on the top level");
            Assert.That(middle.Rail.Node, Is.EqualTo(KsZLevelMappingRailNode.Level));
            Assert.That(top.HereIcon.Visible, Is.True);
            Assert.That(middle.HereIcon.Visible, Is.False);

            Assert.That(bottom.BackdropIcon.Visible, Is.True, "only the bottom draws the backdrop");
            Assert.That(top.BackdropIcon.Visible || middle.BackdropIcon.Visible, Is.False);

            Assert.That(window.AboveSlot.Visible && window.BelowSlot.Visible, Is.True, "a slot to add at each end");
            Assert.That(window.LevelUpButton.Disabled, Is.True, "nothing above the top to travel to");
            Assert.That(window.LevelDownButton.Disabled, Is.False);
        });

        await Client.WaitPost(() => Controller.Window!.Close());
    }

    [Test]
    public async Task WithoutMappingPermissionTheWindowSaysSoAndLocks()
    {
        await StandOnNewMap();
        await Client.WaitPost(() => Controller.ToggleWindow());
        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            Assert.That(Controller.Window!.PermissionNotice.Visible, Is.False, "precondition: the test player maps");
            Assert.That(Controller.Window!.AddAboveButton.Disabled, Is.False);
        });

        var adminManager = Server.ResolveDependency<IAdminManager>();
        await Server.WaitPost(() => adminManager.DeAdmin(ServerSession!));
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            var window = Controller.Window!;
            Assert.That(window.PermissionNotice.Visible, Is.True, "the window says why nothing can be pressed");
            Assert.That(window.AddAboveButton.Disabled, Is.True);
            Assert.That(window.LinkBelowButton.Disabled, Is.True);
            Assert.That(window.SaveStackButton.Disabled, Is.True);
            Assert.That(Rows()[0].DepthInput.Disabled, Is.True);
        });

        await Server.WaitPost(() => adminManager.ReAdmin(ServerSession!));
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            Assert.That(Controller.Window!.PermissionNotice.Visible, Is.False, "and unlocks with the permission back");
            Assert.That(Controller.Window!.AddAboveButton.Disabled, Is.False);
        });
        await Client.WaitPost(() => Controller.Window!.Close());
    }
}
