using Content.Client._KS14.Graphics;
using Content.Client.CombatMode;
using Content.Client.Gameplay;
using Content.Client.Weapons.Ranged.Systems;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.IoC;
using Content.Shared._KS14.Weapons.Ranged.AimRecoil;
using Robust.Client.Graphics;
using Robust.Client.State;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Configuration;
using Robust.Shared.IoC;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Client._KS14.Weapons.Ranged.AimRecoil;

/// <summary>
///     Keeps the crosshair of a gun whose recoil pushes the aim (<see cref="KsAimRecoilComponent"/>), and hides the mouse
///         cursor under it. The cursor is only ever hidden on the game's viewport, so a window, a menu or the chat has the
///         ordinary one whatever happens here.
/// </summary>
public sealed partial class KsAimCrosshairSystem : EntitySystem
{
    /// <summary>
    ///     About how long the crosshair takes to catch up with a push, which comes all at once. Well within the time to
    ///         the next round, so it has got there before it matters.
    /// </summary>
    private const float SmoothingTime = 0.02f;

    [Dependency] private CombatModeSystem _combatModeSystem = default!;
    [Dependency] private GunSystem _gunSystem = default!;
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private IStateManager _stateManager = default!;
    [Dependency] private IUserInterfaceManager _userInterfaceManager = default!;
    [Dependency] private KsAimRecoilSystem _aimRecoilSystem = default!;
    [Dependency] private SystemCollectionHookManager _systemCollectionHookManager = default!;
    [Dependency] private EntityQuery<KsAimRecoilComponent> _aimRecoilQuery = default!;

    private bool _hidesCursor;
    private ICursor? _blankCursor;

    /// <summary>
    ///     The control the cursor is hidden on, and the cursor it had.
    /// </summary>
    private (Control Control, ICursor? Cursor)? _hiddenOn;

    /// <summary>
    ///     The viewport the crosshair is shown in. Null while there is none to show: no such gun, not in combat mode, or
    ///         the mouse is over something else.
    /// </summary>
    public IViewportControl? Viewport { get; private set; }

    public EntityUid GunUid { get; private set; }

    /// <summary>
    ///     What the gun is aimed from: the player, or the mech they sit in.
    /// </summary>
    public EntityUid AimerUid { get; private set; }

    /// <summary>
    ///     How far the aim is drawn off the mouse.
    /// </summary>
    public Angle Offset { get; private set; }

    /// <summary>
    ///     How wide the gun's spread is drawn, side to side.
    /// </summary>
    public Angle Spread { get; private set; }

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_configurationManager, KsCCVars.GunCrosshairHidesCursor, value => _hidesCursor = value, true);
        _systemCollectionHookManager.HookAction(OnDependenciesReady);
    }

    private void OnDependenciesReady(IDependencyCollection dependencyCollection)
    {
        var overlay = new KsAimCrosshairOverlay();
        dependencyCollection.InjectDependencies(overlay, oneOff: true);
        _overlayManager.AddOverlay(overlay);
    }

    public override void Shutdown()
    {
        base.Shutdown();

        // The viewport and its cursor outlive this system.
        Viewport = null;
        ShowCursor();
        _overlayManager.KsRemoveAndDisposeOverlay<KsAimCrosshairOverlay>();
        _blankCursor?.Dispose();
        _blankCursor = null;
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        // While a mouse button is held the cursor belongs to the control it was pressed on.
        UpdateCrosshair(_userInterfaceManager.ControlFocused ?? _userInterfaceManager.CurrentlyHovered, frameTime);
    }

    /// <summary>
    ///     Works the crosshair, and whether the cursor is hidden, out for the mouse being over <paramref name="control"/>.
    /// </summary>
    public void UpdateCrosshair(Control? control, float frameTime)
    {
        UpdateAim(control as IViewportControl, frameTime);

        if (control != null && Viewport != null && _hidesCursor)
            HideCursor(control);
        else
            ShowCursor();
    }

    private void UpdateAim(IViewportControl? viewport, float frameTime)
    {
        // The main viewport is where a click is read as a shot.
        if (viewport == null ||
            viewport != _eyeManager.MainViewport ||
            _stateManager.CurrentState is not GameplayStateBase ||
            !_combatModeSystem.IsInCombatMode() ||
            !_gunSystem.KsTryGetLocalAimedGun(out var gun, out var aimerUid) ||
            !_aimRecoilQuery.TryComp(gun, out var aimRecoilComponent))
        {
            Viewport = null;
            return;
        }

        var offset = _aimRecoilSystem.GetOffset((gun.Owner, aimRecoilComponent));
        var spread = _gunSystem.KsGetNextSpread(gun.Comp);

        // Nothing to ease from on the first frame of a gun.
        var share = Viewport == null || GunUid != gun.Owner ? 1.0 : 1.0 - (double)MathF.Exp(-frameTime / SmoothingTime);
        Offset = new Angle(Offset.Theta + (offset.Theta - Offset.Theta) * share);
        Spread = new Angle(Spread.Theta + (spread.Theta - Spread.Theta) * share);

        Viewport = viewport;
        GunUid = gun.Owner;
        AimerUid = aimerUid;
    }

    private void HideCursor(Control control)
    {
        if (_hiddenOn?.Control == control)
            return;

        ShowCursor();
        _blankCursor ??= _clyde.CreateCursor(new Image<Rgba32>(Configuration.Default, 16, 16, new Rgba32(0, 0, 0, 0)), Vector2i.Zero);
        _hiddenOn = (control, control.CustomCursorShape);
        control.CustomCursorShape = _blankCursor;
    }

    private void ShowCursor()
    {
        if (_hiddenOn is not { } hidden)
            return;

        _hiddenOn = null;
        hidden.Control.CustomCursorShape = hidden.Cursor;
    }
}
