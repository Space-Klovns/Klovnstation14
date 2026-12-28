using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Systems;
using Content.Server._KS14.Sensors.Behaviors;
using Content.Server._KS14.Sensors.Contacts;
using Content.Server._KS14.Sensors.Emissions;
using Content.Shared._KS14.Sensors;
using Content.Shared.Power;
using Content.Shared.Shuttles.BUIStates;
using Content.Shared.Shuttles.Components;
using Robust.Server.GameObjects;

namespace Content.Server._KS14.Sensors.Consoles;

/// <summary>
///     The consoles that show a grid's sensor picture: the buttons on them, when they are sent a new one, and what
///         is attached. A console raises <see cref="KsNavStateBuiltEvent"/> once its nav
///         state is built, and this system attaches the console grid's contact picture
///         (contacts, coverage fans, emitter state). Collecting here rather than inline in
///         ShuttleConsoleSystem keeps the upstream builder free of sensor logic beyond
///         that single raise.
/// </summary>
public sealed partial class KsSensorConsoleSystem : EntitySystem
{
    [Dependency] private UserInterfaceSystem _ui = default!;
    [Dependency] private KsContactPictureSystem _pictures = default!;
    [Dependency] private KsEmissionSystem _emissions = default!;
    [Dependency] private KsElintSystem _elint = default!;
    [Dependency] private KsContactPoolSystem _contactPools = default!;
    [Dependency] private KsSensorCoverageSystem _coverage = default!;
    [Dependency] private ShuttleConsoleSystem _shuttleConsole = default!;
    [Dependency] private RadarConsoleSystem _radarConsole = default!;

    /// <summary>
    ///     The grids whose consoles are to be sent a new picture on the next sensor tick.
    /// </summary>
    private readonly HashSet<EntityUid> _pendingGrids = new();

    /// <summary>
    ///     Sends one to every console on the next sensor tick.
    /// </summary>
    private bool _allPending;

    public override void Initialize()
    {
        base.Initialize();

        // Scoped to the key the toggles are actually drawn on. A raw directed
        // subscription would also fire for a message sent on the console's OTHER
        // interface (WiresUiKey): the engine only checks that the sender is a
        // registered actor of the key the message arrived on, then raises to every
        // subscriber regardless of key. That would let a wires-panel actor bypass
        // UIRequiresLock (which lists only ShuttleConsoleUiKey) and
        // ActivatableUIRequiresPower (which only closes the ActivatableUI key).
        Subs.BuiEvents<KsSensorConsoleComponent>(ShuttleConsoleUiKey.Key, subs =>
        {
            subs.Event<KsToggleRadarMessage>(OnToggleRadar);
            subs.Event<KsToggleJammerMessage>(OnToggleJammer);
            subs.Event<KsElintFocusMessage>(OnElintFocus);
            subs.Event<KsElintClearFocusMessage>(OnElintClearFocus);
            subs.Event<BoundUIOpenedEvent>(OnOpened);
        });

        SubscribeLocalEvent<KsJammerComponent, PowerChangedEvent>(OnEmitterPowerChanged);
        SubscribeLocalEvent<KsJammerComponent, AnchorStateChangedEvent>(OnEmitterAnchorChanged);
        SubscribeLocalEvent<KsJammerComponent, ComponentStartup>(OnEmitterAddedOrRemoved);
        SubscribeLocalEvent<KsJammerComponent, ComponentShutdown>(OnEmitterAddedOrRemoved);
        SubscribeLocalEvent<KsSensorComponent, PowerChangedEvent>(OnEmitterPowerChanged);
        SubscribeLocalEvent<KsSensorComponent, AnchorStateChangedEvent>(OnEmitterAnchorChanged);
        SubscribeLocalEvent<KsSensorComponent, ComponentStartup>(OnEmitterAddedOrRemoved);
        SubscribeLocalEvent<KsSensorComponent, ComponentShutdown>(OnEmitterAddedOrRemoved);
    }

    /// <summary>
    ///     A console used by hand is refreshed at once (ShuttleConsoleSystem), but not one opened any other way.
    /// </summary>
    private void OnOpened(Entity<KsSensorConsoleComponent> ent, ref BoundUIOpenedEvent args)
    {
        ForceConsolePush(Transform(ent).GridUid);
    }

    /// <summary>
    ///     The KS console set is same-grid only (the drone variant is retired), so the
    ///         console's own grid is the grid whose state the buttons were built from.
    /// </summary>
    private void OnToggleRadar(Entity<KsSensorConsoleComponent> ent, ref KsToggleRadarMessage args)
    {
        if (Transform(ent.Owner).GridUid is { } gridUid)
            _emissions.ToggleGridRadar(gridUid);
    }

    private void OnToggleJammer(Entity<KsSensorConsoleComponent> ent, ref KsToggleJammerMessage args)
    {
        if (Transform(ent.Owner).GridUid is { } gridUid)
            _emissions.ToggleGridJammer(gridUid);
    }

    private void OnElintFocus(Entity<KsSensorConsoleComponent> ent, ref KsElintFocusMessage args)
    {
        if (Transform(ent.Owner).GridUid is not { } gridUid || !TryGetEntity(args.Target, out var target))
            return;

        // Fog-of-war gate: only an emitter this console currently ROSTERS may be focused
        // (designated, not tombstoned, this map: the same visibility test the snapshot
        // applies). Anything else would let a modified client probe records the roster
        // hides and read their existence, or a hidden ship's escaped-vs-destroyed fate,
        // off the observable focus state.
        if (!_pictures.CanFocusContact(gridUid, target.Value))
            return;

        _elint.SetGridFocus(gridUid, target.Value);
    }

    private void OnElintClearFocus(Entity<KsSensorConsoleComponent> ent, ref KsElintClearFocusMessage args)
    {
        if (Transform(ent.Owner).GridUid is { } gridUid)
            _elint.SetGridFocus(gridUid, null);
    }

    [SubscribeLocalEvent]
    private void OnNavStateBuilt(ref KsNavStateBuiltEvent ev)
    {
        // Only fork sensor consoles get the contact picture. A vanilla shuttle
        // console has no marker, so its nav state stays exactly as upstream (draw
        // every grid, no sensor data) and it never pays for the coverage sweep.
        if (!HasComp<KsSensorConsoleComponent>(ev.Console))
            return;

        var gridXform = Transform(ev.Console);

        // Anchored consoles only (a handheld scanner or a pocket pAI is not part of
        // the ship's internal datalink), and only while a viewer has the UI open: the
        // stored BUI state PVS-replicates to nearby clients even while closed, so an
        // unwatched console must carry no contacts, and the coverage fan is an
        // occluder-raycast sweep not worth paying for a closed-UI push.
        if (!gridXform.Anchored
            || (!_ui.IsUiOpen(ev.Console, ShuttleConsoleUiKey.Key)
                && !_ui.IsUiOpen(ev.Console, RadarConsoleUiKey.Key)))
        {
            return;
        }

        var collectEv = new KsCollectNavContactsEvent(gridXform.GridUid);
        RaiseLocalEvent(ref collectEv);
        ev.State.KsSensorNav = new KsSensorNavState
        {
            Contacts = collectEv.Contacts,
            Regions = collectEv.Regions,
            Jammed = collectEv.Jammed,
            HasRadar = collectEv.HasRadar,
            RadarActive = collectEv.RadarActive,
            HasJammer = collectEv.HasJammer,
            JammerActive = collectEv.JammerActive,
            HasElint = collectEv.HasElint,
            ElintDeaf = collectEv.ElintDeaf,
            HasRwr = collectEv.HasRwr,
            EmissionLog = collectEv.EmissionLog,
            LifeSigns = collectEv.LifeSigns,
        };
    }

    #region Pushes

    /// <summary>
    ///     Has the next tick send the grid's consoles a new picture even though its contact pool didn't change: a
    ///         radar was toggled on/off, its jam state flipped, an ELINT's analysis advanced. Without a grid, as for a
    ///         mount already torn off its own, every console gets one.
    /// </summary>
    public void ForceConsolePush(EntityUid? gridUid)
    {
        if (gridUid is { } uid)
            _pendingGrids.Add(uid);
        else
            _allPending = true;
    }

    /// <summary>
    ///     Called at the end of the sensor tick: sends fresh pictures to whoever is watching, but only on grids where
    ///         anything actually changed, so a quiet ship generates no console traffic. That covers what a
    ///         datalink partner learns or how it moves too, as hearing it changes the receiver's own pool.
    /// </summary>
    public void PushChanges()
    {
        _contactPools.TakeChanged(_pendingGrids);

        // See KsSensorPushFrameComponent: a watched hull turning is a frame change the client
        // cannot reconstruct itself.
        _coverage.TakeMovedGrids(_pendingGrids);

        if (!_allPending && _pendingGrids.Count == 0)
            return;

        var gridUids = _allPending ? null : _pendingGrids;

        _pictures.BeginShare();
        try
        {
            _shuttleConsole.KsRefreshSensorConsoles(gridUids);
            _radarConsole.KsRefreshOpenUis(gridUids);
        }
        finally
        {
            _pictures.EndShare();
            _pendingGrids.Clear();
            _allPending = false;
        }
    }

    // Everything below changes what a console draws while mutating no contact pool, so
    // without a forced push the change-gated refresh never fires and the picture
    // latches. On a ship with nothing in its pool (a raider alone in a sector) it
    // latches forever. Rotation matters because the jam wedge follows the mount
    // (ThrusterSystem subscribes MoveEvent for the same reason). Mounting, unmounting,
    // powering and unpowering an emitter change the toggles' visibility and ON/OFF
    // labels the same way.
    [SubscribeLocalEvent]
    private void OnJammerMoved(Entity<KsJammerComponent> ent, ref MoveEvent args)
    {
        // Only rotation reshapes the wedge relative to the grid. Translation of the whole
        // ship moves the console's frame with it, so reacting to it would set the flag
        // every tick the ship is under thrust.
        if (args.NewRotation != args.OldRotation)
            ForceConsolePush(Transform(ent).GridUid);
    }

    private void OnEmitterPowerChanged<T>(Entity<T> ent, ref PowerChangedEvent args) where T : IComponent
    {
        ForceConsolePush(Transform(ent).GridUid);
    }

    private void OnEmitterAnchorChanged<T>(Entity<T> ent, ref AnchorStateChangedEvent args) where T : IComponent
    {
        ForceConsolePush(Transform(ent).GridUid);
    }

    private void OnEmitterAddedOrRemoved<T, TEvent>(Entity<T> ent, ref TEvent args) where T : IComponent
    {
        ForceConsolePush(Transform(ent).GridUid);
    }

    // Push a full picture the moment a radar console UI opens, and scrub the
    // stored (PVS-replicated) BUI state when the last viewer leaves. The shuttle
    // console equivalents live as KS14-marked lines in ShuttleConsoleSystem's own
    // handlers: the engine allows only one subscriber per (component, event) pair
    // and it already holds them.
    [SubscribeLocalEvent]
    private void OnRadarConsoleUiOpened(EntityUid uid, RadarConsoleComponent component, BoundUIOpenedEvent args)
    {
        _radarConsole.KsRefreshConsole(uid, component);
    }

    [SubscribeLocalEvent]
    private void OnRadarConsoleUiClosed(EntityUid uid, RadarConsoleComponent component, BoundUIClosedEvent args)
    {
        _radarConsole.KsRefreshConsole(uid, component);
    }

    #endregion
}
