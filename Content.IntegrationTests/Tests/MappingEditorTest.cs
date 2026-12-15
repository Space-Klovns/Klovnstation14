using Content.Client.Gameplay;
using Content.Client.Mapping;
using Content.Client._KS14.Mapping; // KS14
using Content.Client.UserInterface.Systems.EscapeMenu; // KS14
using Content.IntegrationTests.Fixtures;
using Robust.Client.State;
using Robust.Client.UserInterface; // KS14
using Robust.Shared.Localization; // KS14
using Robust.Client.Graphics; // KS14
using Robust.Client.GameObjects; // KS14
using Robust.Shared.Input; // KS14
using Robust.Shared.GameObjects; // KS14
using Robust.Shared.Map; // KS14
using System.Linq; // KS14

namespace Content.IntegrationTests.Tests;

[TestFixture]
public sealed class MappingEditorTest : GameTest
{
    [Test]
    public async Task StopHardCodingWidgetsJesusChristTest()
    {
        var pair = Pair;
        var client = pair.Client;
        var state = client.ResolveDependency<IStateManager>();

        KsMappingVisibilityWindow visibilityWindow = default!; // KS14
        var initialLight = false; // KS14
        await client.WaitPost(() =>
        {
            Assert.DoesNotThrow(() =>
            {
                state.RequestStateChange<MappingState>();
            });
        });

        // arbitrary short time
        await client.WaitRunTicks(30);

        // KS14 start: verify curated folders reach the editor and contain placeable entries
        await client.WaitPost(() =>
        {
            var ui = client.ResolveDependency<IUserInterfaceManager>();
            var screen = (MappingScreen) ui.ActiveScreen!;
            // KS14: mapping has no top menu bar, but Escape must still open and close the menu.
            var escape = ui.GetUIController<EscapeUIController>();
            Assert.DoesNotThrow(escape.ToggleWindow);
            Assert.That(ui.WindowRoot.Children.OfType<Content.Client.Options.UI.EscapeMenu>().Any(window => window.IsOpen), Is.True);
            Assert.DoesNotThrow(escape.ToggleWindow);
            Assert.That(ui.WindowRoot.Children.OfType<Content.Client.Options.UI.EscapeMenu>().Any(window => window.IsOpen), Is.False);
            var roots = screen.Entities.PrototypeList.Children.OfType<MappingSpawnButton>()
                .Select(button => button.Prototype).Where(proto => proto != null).ToArray();
            var walls = roots.Single(proto => proto!.Name == Loc.GetString("ks-mapping-folder-walls"))!;
            var reinforced = walls.Children!.Single(proto => proto.Name == Loc.GetString("ks-mapping-folder-wallreinforced"));
            Assert.That(reinforced.Children!.Any(proto => proto.Prototype?.ID == "WallReinforced"), Is.True);
            var airlocks = roots.Single(proto => proto!.Name == Loc.GetString("ks-mapping-folder-airlocks"))!;
            Assert.That(airlocks.Children!.SelectMany(folder => folder.Children ?? [])
                .Any(proto => proto.Prototype?.ID.Contains("Assembly") == true), Is.False);
            var visibility = ui.GetUIController<KsMappingVisibilityUIController>();
            Assert.DoesNotThrow(() => visibility.ToggleWindow());
            visibilityWindow = ui.WindowRoot.Children.OfType<KsMappingVisibilityWindow>().Single();
            initialLight = client.ResolveDependency<ILightManager>().Enabled;
        });
        foreach (var keyState in new[] { BoundKeyState.Down, BoundKeyState.Up })
        {
            var button = visibilityWindow.Light;
            var position = button.PixelSize / 2;
            var args = new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, keyState,
                new ScreenCoordinates(button.GlobalPixelPosition + position, default), true,
                position / button.UIScale, position);
            await client.DoGuiEvent(button, args);
        }
        await client.WaitPost(() => Assert.That(client.ResolveDependency<ILightManager>().Enabled, Is.EqualTo(!initialLight)));
        SpriteComponent wallSprite = default!;
        EntityUid wall = default;
        await client.WaitPost(() =>
        {
            wall = CEntMan.SpawnEntity("WallSolid", MapCoordinates.Nullspace);
            wallSprite = CEntMan.GetComponent<SpriteComponent>(wall);
            Assert.That(wallSprite.Visible, Is.True);
        });
        foreach (var keyState in new[] { BoundKeyState.Down, BoundKeyState.Up })
        {
            var button = visibilityWindow.Walls;
            var position = button.PixelSize / 2;
            var args = new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, keyState,
                new ScreenCoordinates(button.GlobalPixelPosition + position, default), true,
                position / button.UIScale, position);
            await client.DoGuiEvent(button, args);
        }
        await client.WaitPost(() =>
        {
            Assert.That(wallSprite.Visible, Is.False);
            Assert.That(CEntMan.HasComponent<KsMappingHiddenComponent>(wall), Is.True);
        });
        // KS14 end

        await client.WaitPost(() =>
        {
            Assert.DoesNotThrow(() =>
            {
                state.RequestStateChange<GameplayState>();
            });
            Assert.That(client.ResolveDependency<ILightManager>().Enabled, Is.EqualTo(initialLight)); // KS14: restore visibility on exit
            Assert.That(wallSprite.Visible, Is.True); // KS14: restore wall visibility on exit
            Assert.That(CEntMan.HasComponent<KsMappingHiddenComponent>(wall), Is.False); // KS14: restore ambient occlusion
            CEntMan.DeleteEntity(wall); // KS14
        });
    }
}
