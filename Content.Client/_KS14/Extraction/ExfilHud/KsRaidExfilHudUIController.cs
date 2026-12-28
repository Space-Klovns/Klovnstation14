using Content.Client.UserInterface.Screens;
using Content.Client.UserInterface.Systems.Actions.Widgets;
using Content.Client.UserInterface.Systems.Gameplay;
using Content.Client.UserInterface.Systems.MenuBar.Widgets;
using JetBrains.Annotations;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.Controllers;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Extraction.ExfilHud;

/// <summary>
///     Puts the exfil panel (<see cref="KsRaidExfilHudControl"/>) on the game screen and feeds it what
///         <see cref="KsRaidExfilHudSystem"/> works out, every frame. The panel is made again with each screen, and
///         where it goes depends on which: left of the chat, or, where the chat has a sidebar, left of the sidebar.
/// </summary>
[UsedImplicitly]
public sealed partial class KsRaidExfilHudUIController : UIController
{
    /// <summary>
    ///     The most a frame counts for, in seconds: a hitch as the panel opens must not swallow the unfolding.
    /// </summary>
    private const float LongestFrameTime = 0.05f;

    [UISystemDependency] private readonly KsRaidExfilHudSystem? _hudSystem = default!;

    private KsRaidExfilHudControl? _control;
    private FrameDriver? _driver;

    // What the panel is placed by (KsRaidExfilHudControl.Place), all of them parts of the current screen.
    private Control? _leftOf;
    private Control? _levelWith;
    private Control? _clearOf;
    private Control? _votes;

    public override void Initialize()
    {
        base.Initialize();

        var gameplayStateLoad = UIManager.GetUIController<GameplayStateLoadController>();
        gameplayStateLoad.OnScreenLoad += OnScreenLoad;
        gameplayStateLoad.OnScreenUnload += OnScreenUnload;
    }

    private void OnScreenLoad()
    {
        if (UIManager.ActiveScreen is not InGameScreen screen)
            return;

        LayoutContainer container = screen;
        var topBar = screen.GetWidget<GameTopMenuBar>();
        if (screen is SeparatedChatGameScreen)
        {
            // The top bar is the top of the sidebar, and the actions run along the top of the viewport.
            container = screen.FindControl<LayoutContainer>("ViewportContainer");
            _leftOf = null;
            _levelWith = topBar;
            _clearOf = screen.GetWidget<ActionsBar>()?.ActionsContainer;
        }
        else
        {
            _leftOf = screen.ChatBox;
            _levelWith = screen.ChatBox;
            _clearOf = topBar;
        }

        // Votes open below whatever has the left of the screen. The mapping editor's has none.
        _votes = screen switch
        {
            DefaultGameScreen game => game.VoteMenu,
            SeparatedChatGameScreen separated => separated.VoteMenu,
            _ => null,
        };

        _driver = new FrameDriver(this);
        container.AddChild(_driver);
        _control = new KsRaidExfilHudControl();
        container.AddChild(_control);
    }

    private void OnScreenUnload()
    {
        _control?.Orphan();
        _control = null;
        _driver?.Orphan();
        _driver = null;
        _leftOf = null;
        _levelWith = null;
        _clearOf = null;
        _votes = null;
    }

    private void UpdatePanel(float frameTime)
    {
        if (_control == null)
            return;

        KsRaidExfilHudView? view = null;
        if (_hudSystem != null && _hudSystem.TryGetView(out var found))
            view = found;

        _control.Apply(view, MathF.Min(frameTime, LongestFrameTime));
        if (_control.Visible && _levelWith != null)
            _control.Place(_leftOf, _levelWith, _clearOf, clearOfNext: _votes);
    }

    /// <summary>
    ///     Updates the panel each frame, from the screen rather than from the controller: controllers update after the
    ///         frame's layout, so a panel or a row they just showed would be drawn once with nothing laid out.
    /// </summary>
    private sealed class FrameDriver(KsRaidExfilHudUIController controller) : Control
    {
        protected override void FrameUpdate(FrameEventArgs args)
        {
            base.FrameUpdate(args);
            controller.UpdatePanel(args.DeltaSeconds);
        }
    }
}
