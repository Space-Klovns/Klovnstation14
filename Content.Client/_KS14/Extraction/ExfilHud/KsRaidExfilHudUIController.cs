using Content.Client.UserInterface.Systems.Gameplay;
using JetBrains.Annotations;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.Controllers;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Extraction.ExfilHud;

/// <summary>
///     Puts the exfil panel (<see cref="KsRaidExfilHudControl"/>) on the game screen and feeds it what
///         <see cref="KsRaidExfilHudSystem"/> works out, every frame. The panel is made again with each screen.
/// </summary>
[UsedImplicitly]
public sealed partial class KsRaidExfilHudUIController : UIController
{
    [UISystemDependency] private readonly KsRaidExfilHudSystem? _hudSystem = default!;

    private KsRaidExfilHudControl? _control;

    public override void Initialize()
    {
        base.Initialize();

        var gameplayStateLoad = UIManager.GetUIController<GameplayStateLoadController>();
        gameplayStateLoad.OnScreenLoad += OnScreenLoad;
        gameplayStateLoad.OnScreenUnload += OnScreenUnload;
    }

    private void OnScreenLoad()
    {
        if (UIManager.ActiveScreen is not { } screen)
            return;

        _control = new KsRaidExfilHudControl();
        screen.AddChild(_control);
        LayoutContainer.SetAnchorAndMarginPreset(_control, LayoutContainer.LayoutPreset.TopLeft, margin: 10);

        // Below the top bar's buttons.
        LayoutContainer.SetMarginTop(_control, 56);
    }

    private void OnScreenUnload()
    {
        _control?.Orphan();
        _control = null;
    }

    public override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        if (_control == null)
            return;

        KsRaidExfilHudView? view = null;
        if (_hudSystem != null && _hudSystem.TryGetView(out var found))
            view = found;

        _control.Apply(view, args.DeltaSeconds);
    }
}
