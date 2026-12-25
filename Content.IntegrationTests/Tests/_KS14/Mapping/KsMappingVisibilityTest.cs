using System.Collections.Generic;
using System.Linq;
using Content.Client._KS14.Mapping;
using Content.Client.Mapping;
using Content.Client.Markers;
using Content.Client.SubFloor;
using Content.IntegrationTests.Fixtures;
using Robust.Client.GameObjects;
using Robust.Client.State;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Mapping;

/// <summary>
///     <see cref="KsMappingVisibilityUIController"/>: a group's children follow it, pipe spawners hide on their own, and
///     closing the window undoes everything.
/// </summary>
[TestFixture]
[TestOf(typeof(KsMappingVisibilityUIController))]
public sealed class KsMappingVisibilityTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: MarkerBase
  id: KsTestMappingVisibilityPipeSpawner
  components:
  - type: Tag
    tags:
    - KsPipeShapeSpawner

- type: entity
  parent: MarkerBase
  id: KsTestMappingVisibilityMarker
";

    // Not static: these only exist in the test YAML above, and the linter validates static id fields.
    private readonly EntProtoId _pipeSpawner = "KsTestMappingVisibilityPipeSpawner";
    private readonly EntProtoId _marker = "KsTestMappingVisibilityMarker";
    private static readonly EntProtoId Wall = "WallSolid";

    private KsMappingVisibilityWindow _window = default!;
    private readonly List<EntityUid> _spawned = new();

    public override async Task DoTeardown()
    {
        var client = Pair.Client;
        await client.WaitPost(() =>
        {
            if (_window is { IsOpen: true })
                _window.Close();

            foreach (var uid in _spawned)
            {
                if (client.EntMan.EntityExists(uid))
                    client.EntMan.DeleteEntity(uid);
            }
        });

        await base.DoTeardown();
    }

    private async Task OpenWindow()
    {
        var client = Pair.Client;
        await client.WaitPost(() =>
        {
            var ui = client.ResolveDependency<IUserInterfaceManager>();
            ui.GetUIController<KsMappingVisibilityUIController>().ToggleWindow();
            _window = ui.WindowRoot.Children.OfType<KsMappingVisibilityWindow>().Single(window => window.IsOpen);
        });
        await client.WaitRunTicks(2);
    }

    private async Task<Entity<SpriteComponent>> Spawn(EntProtoId prototype)
    {
        var client = Pair.Client;
        Entity<SpriteComponent> entity = default;
        await client.WaitPost(() =>
        {
            var uid = client.EntMan.SpawnEntity(prototype, MapCoordinates.Nullspace);
            _spawned.Add(uid);
            entity = (uid, client.EntMan.GetComponent<SpriteComponent>(uid));
        });
        return entity;
    }

    /// <summary>
    ///     Clicks a toggle as a player would, so a disabled one ignores it.
    /// </summary>
    private async Task Click(BaseButton button)
    {
        var client = Pair.Client;
        foreach (var keyState in new[] { BoundKeyState.Down, BoundKeyState.Up })
        {
            var position = button.PixelSize / 2;
            var args = new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, keyState,
                new ScreenCoordinates(button.GlobalPixelPosition + position, default), true,
                position / button.UIScale, position);
            await client.DoGuiEvent(button, args);
        }

        await client.WaitRunTicks(1);
    }

    [Test]
    public async Task GroupOffDisablesAndHidesItsChildren()
    {
        var client = Pair.Client;
        await OpenWindow();
        var wall = await Spawn(Wall);

        await Click(_window.Walls);
        await client.WaitAssertion(() => Assert.That(wall.Comp.Visible, Is.False, "The wall toggle didn't hide the wall."));

        await Click(_window.Entities);
        await client.WaitAssertion(() =>
        {
            Assert.That(_window.Walls.Disabled, Is.True, "A child toggle stayed enabled with its group off.");
            Assert.That(_window.Markers.Disabled, Is.True);
            Assert.That(_window.Light.Disabled, Is.False, "A toggle outside the group was disabled.");
        });

        // A disabled child ignores clicks, and keeps its own setting for when its group comes back.
        await Click(_window.Walls);
        await client.WaitAssertion(() => Assert.That(_window.Walls.Pressed, Is.False, "A disabled child toggle was clicked."));

        await Click(_window.Entities);
        await client.WaitAssertion(() =>
        {
            Assert.That(_window.Walls.Disabled, Is.False);
            Assert.That(wall.Comp.Visible, Is.False, "Turning the group back on showed a child that was off.");
        });

        await Click(_window.Walls);
        await client.WaitAssertion(() => Assert.That(wall.Comp.Visible, Is.True));
    }

    [Test]
    public async Task UnderfloorGroupHidesPipesAndCables()
    {
        var client = Pair.Client;
        await OpenWindow();

        await client.WaitAssertion(() => Assert.That(_window.Atmos.Disabled, Is.False));
        await Click(_window.Underfloor);
        await client.WaitAssertion(() =>
        {
            Assert.That(_window.Atmos.Disabled, Is.True);
            Assert.That(_window.Cables.Disabled, Is.True);
            Assert.That(_window.SubFloor.Disabled, Is.True);
            Assert.That(_window.PipeSpawners.Disabled, Is.True, "A grandchild toggle stayed enabled with its group's group off.");
        });
    }

    [Test]
    public async Task PipeSpawnersHideWithAtmosNotMarkers()
    {
        var client = Pair.Client;
        // The toggles open as the marker system has them.
        await client.WaitPost(() => client.System<MarkerSystem>().MarkersVisible = true);
        await OpenWindow();
        var pipeSpawner = await Spawn(_pipeSpawner);
        var marker = await Spawn(_marker);

        await client.WaitAssertion(() =>
        {
            Assert.That(pipeSpawner.Comp.Visible, Is.True);
            Assert.That(marker.Comp.Visible, Is.True);
        });

        await Click(_window.Markers);
        await client.WaitAssertion(() =>
        {
            Assert.That(marker.Comp.Visible, Is.False, "The marker toggle didn't hide markers.");
            Assert.That(pipeSpawner.Comp.Visible, Is.True, "The marker toggle hid pipe spawners.");
        });

        await Click(_window.PipeSpawners);
        await Click(_window.Markers);
        await client.WaitAssertion(() =>
        {
            Assert.That(pipeSpawner.Comp.Visible, Is.False, "The pipe spawner toggle didn't hide pipe spawners.");
            Assert.That(marker.Comp.Visible, Is.True, "The pipe spawner toggle hid another marker.");
        });

        await Click(_window.PipeSpawners);
        await Click(_window.Atmos);
        await client.WaitAssertion(() =>
        {
            Assert.That(_window.PipeSpawners.Disabled, Is.True, "Pipe spawners didn't follow the atmos group.");
            Assert.That(pipeSpawner.Comp.Visible, Is.False, "Turning atmos off didn't hide pipe spawners.");
            Assert.That(marker.Comp.Visible, Is.True);
        });
    }

    /// <summary>
    ///     A marker hidden while markers were off is shown again on close if markers were on before the window opened.
    /// </summary>
    [Test]
    public async Task ClosingShowsMarkersHiddenWhileMarkersWereOff()
    {
        var client = Pair.Client;
        var markerSystem = client.System<MarkerSystem>();
        var marker = await Spawn(_marker);
        await client.WaitPost(() => markerSystem.MarkersVisible = true);

        try
        {
            await OpenWindow();
            await Click(_window.Markers);
            await Click(_window.Entities);
            await client.WaitPost(() => _window.Close());
            await client.WaitAssertion(() =>
            {
                Assert.That(markerSystem.MarkersVisible, Is.True);
                Assert.That(marker.Comp.Visible, Is.True, "A marker hidden while markers were off stayed hidden after closing.");
            });
        }
        finally
        {
            await client.WaitPost(() => markerSystem.MarkersVisible = false);
        }
    }

    /// <summary>
    ///     Commands and the sandbox panel change lighting, FOV, markers and revealing under tiles without the window: its
    ///     toggles follow, and a group turned back on from outside brings back its children.
    /// </summary>
    [Test]
    public async Task TogglesFollowSettingsChangedElsewhere()
    {
        var client = Pair.Client;
        var lightManager = client.ResolveDependency<ILightManager>();
        var eyeManager = client.ResolveDependency<IEyeManager>();
        await OpenWindow();

        // As togglelight, togglefov, showmarkers and the sandbox panel's subfloor button do.
        await client.WaitPost(() =>
        {
            lightManager.Enabled = true;
            eyeManager.CurrentEye.DrawFov = true;
            client.System<SubFloorHideSystem>().ShowAll = !_window.SubFloor.Pressed;
            client.System<MarkerSystem>().MarkersVisible = !_window.Markers.Pressed;
        });
        await client.WaitRunTicks(2);
        await client.WaitAssertion(() =>
        {
            Assert.That(_window.Light.Pressed, Is.True, "The lighting toggle didn't follow lighting turned on elsewhere.");
            Assert.That(_window.Fov.Pressed, Is.True, "The FOV toggle didn't follow FOV turned on elsewhere.");
            Assert.That(_window.SubFloor.Pressed, Is.EqualTo(client.System<SubFloorHideSystem>().ShowAll),
                "The reveal-under-tiles toggle didn't follow a change made elsewhere.");
            Assert.That(_window.Markers.Pressed, Is.EqualTo(client.System<MarkerSystem>().MarkersVisible),
                "The markers toggle didn't follow a change made elsewhere.");
            Assert.That(_window.PipeSpawners.Pressed, Is.EqualTo(client.System<MarkerSystem>().MarkersVisible),
                "Showing or hiding every marker elsewhere left the pipe spawner toggle behind.");
        });

        await client.WaitPost(() => lightManager.Enabled = false);
        await client.WaitRunTicks(2);
        await client.WaitAssertion(() =>
        {
            Assert.That(_window.Light.Pressed, Is.False, "The lighting toggle didn't follow lighting turned off elsewhere.");
            Assert.That(_window.Fov.Disabled, Is.True, "Lighting turned off elsewhere left its children enabled.");
            Assert.That(_window.Fov.Pressed, Is.True, "A child lost its own setting when its group was turned off elsewhere.");
        });

        await client.WaitPost(() => lightManager.Enabled = true);
        await client.WaitRunTicks(2);
        await client.WaitAssertion(() =>
        {
            Assert.That(_window.Fov.Disabled, Is.False);
            Assert.That(eyeManager.CurrentEye.DrawFov, Is.True, "Lighting turned back on elsewhere didn't bring FOV back.");
        });
    }

    [Test]
    public async Task ClosingTheWindowUndoesEverything()
    {
        var client = Pair.Client;
        var lightManager = client.ResolveDependency<ILightManager>();
        var initialLight = false;
        var initialMarkers = false;
        await client.WaitPost(() =>
        {
            initialLight = lightManager.Enabled;
            initialMarkers = client.System<MarkerSystem>().MarkersVisible;
        });

        await OpenWindow();
        var wall = await Spawn(Wall);
        await Click(_window.Light);
        await Click(_window.Markers);
        await Click(_window.Walls);
        await client.WaitAssertion(() =>
        {
            Assert.That(lightManager.Enabled, Is.Not.EqualTo(initialLight));
            Assert.That(wall.Comp.Visible, Is.False);
            Assert.That(client.EntMan.HasComponent<KsMappingHiddenComponent>(wall), Is.True);
        });

        await client.WaitPost(() => _window.Close());
        await client.WaitAssertion(() =>
        {
            Assert.That(lightManager.Enabled, Is.EqualTo(initialLight), "Closing the window didn't restore lighting.");
            Assert.That(client.System<MarkerSystem>().MarkersVisible, Is.EqualTo(initialMarkers), "Closing the window didn't restore markers.");
            Assert.That(wall.Comp.Visible, Is.True, "Closing the window didn't show the hidden wall.");
            Assert.That(client.EntMan.HasComponent<KsMappingHiddenComponent>(wall), Is.False);
        });

        // Reopened, it starts from the restored state.
        await OpenWindow();
        await client.WaitAssertion(() =>
        {
            Assert.That(_window.Walls.Pressed, Is.True);
            Assert.That(_window.Light.Pressed, Is.EqualTo(initialLight));
        });
    }

    /// <summary>
    ///     Leaving the mapping editor by disconnecting resets the window after the entity systems are already gone.
    /// </summary>
    [Test]
    public async Task DisconnectingFromTheMappingEditorIsSafe()
    {
        var client = Pair.Client;
        var stateManager = client.ResolveDependency<IStateManager>();
        await client.WaitPost(() => stateManager.RequestStateChange<MappingState>());
        await client.WaitRunTicks(30);

        await OpenWindow();
        var wall = await Spawn(Wall);
        await Click(_window.Walls);
        await client.WaitAssertion(() => Assert.That(wall.Comp.Visible, Is.False));

        await client.WaitPost(() => client.ResolveDependency<IClientNetManager>().ClientDisconnect("Testing the mapping visibility reset."));
        await Pair.RunTicksSync(5);
        await client.WaitAssertion(() => Assert.That(stateManager.CurrentState, Is.Not.InstanceOf<MappingState>()));
    }

    [Test]
    public async Task HiddenMarkersStayHiddenWhenAnotherToggleIsPressed()
    {
        var client = Pair.Client;
        await client.WaitPost(() => client.System<MarkerSystem>().MarkersVisible = false);
        await OpenWindow();
        var pipeSpawner = await Spawn(_pipeSpawner);
        await client.WaitAssertion(() => Assert.That(_window.PipeSpawners.Pressed, Is.False, "The toggle should match what is shown."));

        await Click(_window.Light);
        await client.WaitAssertion(() =>
        {
            Assert.That(client.System<MarkerSystem>().MarkersVisible, Is.False, "Toggling light showed the markers.");
            Assert.That(pipeSpawner.Comp.Visible, Is.False);
        });

        await Click(_window.PipeSpawners);
        await client.WaitAssertion(() => Assert.That(pipeSpawner.Comp.Visible, Is.True, "Its own toggle should show it."));
    }
}
