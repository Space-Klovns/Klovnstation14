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
    ///     Set when what consoles show changed without a change to any contact pool (a
    ///         radar toggled on/off, a grid's jam state flipped), so the next tick's
    ///         change-gated push still fires and the ON/OFF label, emitting cone and
    ///         JAMMED alarm never go stale.
    /// </summary>
    private bool _forceConsolePush;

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
    ///     Forces the next tick's console push even though no contact pool changed.
    /// </summary>
    public void ForceConsolePush()
    {
        _forceConsolePush = true;
    }

    /// <summary>
    ///     Called at the end of the sensor tick: sends fresh pictures to whoever is watching, but only if anything actually
    ///         changed, so a quiet sector generates no console traffic.
    /// </summary>
    public void PushChanges()
    {
        var push = _contactPools.TakeChanged();

        push |= _forceConsolePush;
        _forceConsolePush = false;

        // See KsSensorPushYawComponent: a watched hull turning is a frame change the client
        // cannot reconstruct itself.
        push |= _coverage.WatchedGridYawed();

        if (!push)
            return;

        _pictures.BeginShare();
        try
        {
            _shuttleConsole.KsRefreshSensorConsoles();
            _radarConsole.KsRefreshOpenUis();
        }
        finally
        {
            _pictures.EndShare();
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
            ForceConsolePush();
    }

    private void OnEmitterPowerChanged<T>(Entity<T> ent, ref PowerChangedEvent args) where T : IComponent
    {
        ForceConsolePush();
    }

    private void OnEmitterAnchorChanged<T>(Entity<T> ent, ref AnchorStateChangedEvent args) where T : IComponent
    {
        ForceConsolePush();
    }

    private void OnEmitterAddedOrRemoved<T, TEvent>(Entity<T> ent, ref TEvent args) where T : IComponent
    {
        ForceConsolePush();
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
