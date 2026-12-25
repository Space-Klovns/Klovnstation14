using System.Numerics;
using Content.Client._KS14.Graphics;
using Content.Client.CombatMode;
using Content.Client.Gameplay;
using Content.Client.Weapons.Ranged.Systems;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.IoC;
using Content.Shared._KS14.Weapons.Ranged.AimRecoil;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.State;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Configuration;
using Robust.Shared.IoC;
using Robust.Shared.Map;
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
    [Dependency] private IInputManager _inputManager = default!;
    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private IStateManager _stateManager = default!;
    [Dependency] private IUserInterfaceManager _userInterfaceManager = default!;
    [Dependency] private KsAimRecoilSystem _aimRecoilSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private SystemCollectionHookManager _systemCollectionHookManager = default!;
    [Dependency] private EntityQuery<KsAimRecoilComponent> _aimRecoilQuery = default!;

    // CombatModeIndicatorsOverlay's own.
    private const float SightScale = 0.6f;
    private const float MaxUiScale = 1.25f;
    private const float SightMargin = 7f;

    /// <summary>
    ///     How far the ring of the gun sight is from its middle, as a share of the texture's width.
    /// </summary>
    private const float RingRadius = 0.385f;

    /// <summary>
    ///     The furthest from the ring's middle that spread is counted, in pixels at a scale of 1.
    /// </summary>
    private const float MaxRingRadius = 90f;

    /// <summary>
    ///     How much of what the spread is past the ring the ring grows by. All of it was too busy to look at.
    /// </summary>
    private const float GrowShare = 0.5f;

    /// <summary>
    ///     How far the ring's outer edge is from its middle, as a share of the texture's width.
    /// </summary>
    private const float RingEdge = 0.45f;

    private const float SightTextureSize = 64f;

    private bool _hidesCursor;
    private ICursor? _blankCursor;

    /// <summary>
    ///     The control the cursor is hidden on, and the cursor it had.
    /// </summary>
    private (Control Control, ICursor? Cursor)? _hiddenOn;

    /// <summary>
    ///     The viewport the crosshair stands in for the cursor in. Null while there is no need: no gun with recoil, not in combat mode, or
    ///         the mouse is over something else.
    /// </summary>
    public IViewportControl? Viewport { get; private set; }

    /// <summary>
    ///     The viewport a gun is aimed in, one without recoil included: the ordinary crosshair and the cursor stay for that
    ///         one, but the ring shows its spread all the same.
    /// </summary>
    private IViewportControl? _aimedViewport;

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
    ///     How much wider than at rest firing has made the gun's spread, side to side, as the ring shows it.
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
        _aimedViewport = null;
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

    /// <summary>
    ///     How a gun's crosshair is laid out on the screen.
    /// </summary>
    /// <param name="Position">Its middle: the mouse, or where recoil has pushed the aim.</param>
    /// <param name="Scale">The UI's scale, as far as the crosshair follows it.</param>
    /// <param name="Grow">How many times its usual size it is.</param>
    public readonly record struct Sight(Vector2 Position, float Scale, float Grow)
    {
        /// <summary>
        ///     The width of the crosshair's dark copy, which the light one is drawn a little outside of.
        /// </summary>
        public float StrokeSize => SightTextureSize * SightScale * Scale * Grow;

        public float MainSize => (SightTextureSize * SightScale * Scale + SightMargin) * Grow;

        /// <summary>
        ///     How far from the middle the ring's outer edge is.
        /// </summary>
        public float Radius => MainSize * RingEdge;
    }

    /// <summary>
    ///     Where to draw the crosshair of the gun in hand in <paramref name="viewport"/>.
    /// </summary>
    /// <returns>False if the mouse is not over <paramref name="mapId"/>.</returns>
    public bool TryGetSight(IViewportControl viewport, MapId mapId, out Sight sight)
    {
        var mouse = _inputManager.MouseScreenPosition;
        var mouseMap = _eyeManager.PixelToMap(mouse);
        var scale = MathF.Min((viewport as Control)?.UIScale ?? 1f, MaxUiScale);
        sight = new Sight(mouse.Position, scale, 1f);
        if (mouseMap.MapId == MapId.Nullspace || mouseMap.MapId != mapId)
            return false;

        if (_aimedViewport != viewport || !EntityManager.TransformQuery.HasComp(AimerUid))
            return true;

        var aimerMap = _transformSystem.GetMapCoordinates(AimerUid);
        if (aimerMap.MapId != mouseMap.MapId)
            return true;

        // Only the push is taken through the world and back: with none, the crosshair is on the mouse to the pixel.
        var pushedPosition = aimerMap.Position + Offset.RotateVec(mouseMap.Position - aimerMap.Position);
        var mouseScreen = viewport.WorldToScreen(mouseMap.Position);
        var position = mouse.Position + viewport.WorldToScreen(pushedPosition) - mouseScreen;

        // A round lands within half the spread either way. Of how far that is past the ring, it grows by a share.
        var halfSpread = Math.Min(Spread.Theta * 0.5, MathHelper.PiOver4);
        var reach = (mouseScreen - viewport.WorldToScreen(aimerMap.Position)).Length();
        var spreadRadius = MathF.Min(reach * (float)Math.Tan(halfSpread), MaxRingRadius * scale);
        var grow = 1f + MathF.Max(0f, spreadRadius / (sight.MainSize * RingRadius) - 1f) * GrowShare;

        if (float.IsFinite(position.X) && float.IsFinite(position.Y) && float.IsFinite(grow))
            sight = new Sight(position, scale, grow);

        return true;
    }

    private void UpdateAim(IViewportControl? viewport, float frameTime)
    {
        // The main viewport is where a click is read as a shot.
        if (viewport == null ||
            viewport != _eyeManager.MainViewport ||
            _stateManager.CurrentState is not GameplayStateBase ||
            !_combatModeSystem.IsInCombatMode() ||
            !_gunSystem.KsTryGetLocalAimedGun(out var gun, out var aimerUid))
        {
            Viewport = null;
            _aimedViewport = null;
            return;
        }

        var offset = _aimRecoilSystem.GetOffset(gun.Owner);
        var spread = _gunSystem.KsGetBuiltUpSpread(gun.Comp);

        // Nothing to ease from on the first frame of a gun.
        var share = _aimedViewport == null || GunUid != gun.Owner ? 1.0 : 1.0 - (double)MathF.Exp(-frameTime / SmoothingTime);
        Offset = new Angle(Offset.Theta + (offset.Theta - Offset.Theta) * share);
        Spread = new Angle(Spread.Theta + (spread.Theta - Spread.Theta) * share);

        _aimedViewport = viewport;
        Viewport = _aimRecoilQuery.HasComp(gun) ? viewport : null;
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
