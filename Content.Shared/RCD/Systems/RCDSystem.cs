using Content.Shared._KS14.PopupLocalization; // KS14: deferred popup localization
using Content.Shared.Administration.Logs;
using Content.Shared.Charges.Systems;
using Content.Shared.Construction;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.RCD.Components;
using Content.Shared.Tag;
using Content.Shared.Tiles;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Dynamics;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using System.Linq;
// Starlight Start
/* using Content.Shared.Atmos.EntitySystems; */ // KS14: removed, pipe layers now resolved via variant collection
using Content.Shared.Atmos.Components;
using Content.Shared._Starlight.Atmos.EntitySystems;
using Content.Shared.Hands.Components;
using System.Numerics;
using Content.Shared.Verbs;
using Robust.Shared.Utility;
using Content.Shared.NodeContainer;
using Content.Shared.Atmos;
using Content.Shared._Starlight.Atmos;
using Content.Shared._Starlight.Atmos.Components;
using Content.Shared.Prototypes;
using Content.Shared._Starlight.Plumbing.Components;
// Starlight End
using Content.Shared._KS14.Plumbing.LiquidPump; // KS14
using Content.Shared.Whitelist; // KS14: liquid pump source whitelist

namespace Content.Shared.RCD.Systems;

public sealed partial class RCDSystem : EntitySystem
{
    [Dependency] private _KS14.Speczones.SharedSpeczoneSystem _speczoneSystem = default!; // KS14
    [Dependency] private _KS14.Tiles.KsBuildGridSystem _ksBuildGrid = default!; // KS14
    [Dependency] private EntityWhitelistSystem _entityWhitelist = default!; // KS14: liquid pump source whitelist
    [Dependency] private INetManager _net = default!;
    [Dependency] private ISharedAdminLogManager _adminLogger = default!;
    [Dependency] private ITileDefinitionManager _tileDefMan = default!;
    [Dependency] private FloorTileSystem _floors = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedChargesSystem _sharedCharges = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private TurfSystem _turf = default!;
    [Dependency] private TileSystem _tile = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private TagSystem _tags = default!;
    // Starlight Start
    /* [Dependency] private SharedAtmosPipeLayersSystem _pipeLayersSystem = default!; */ // KS14: removed, pipe layers now resolved via variant collection
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private PipeRestrictOverlapSystem _pipeOverlap = default!;
    // Starlight End

    private readonly int _instantConstructionDelay = 0;
    private readonly EntProtoId _instantConstructionFx = "EffectRCDConstruct0";
    private readonly ProtoId<RCDPrototype> _deconstructTileProto = "DeconstructTile";
    private readonly ProtoId<RCDPrototype> _deconstructLatticeProto = "DeconstructLattice";
    private static readonly ProtoId<TagPrototype> CatwalkTag = "Catwalk";

    private HashSet<EntityUid> _intersectingEntities = new();
    /* private AtmosPipeLayer _currentLayer = AtmosPipeLayer.Primary; */ // KS14: removed, the layer now travels with each operation

    // Goob
    /// <summary>
    ///     Affects how much of original price of something constructed
    ///         by RCD, should be returned when deconstructing it.
    /// </summary>
    public const int DeconstructCostReturnDivisor = 2;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RCDComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<RCDComponent, ExaminedEvent>(OnExamine);
        SubscribeLocalEvent<RCDComponent, AfterInteractEvent>(OnAfterInteract);
        SubscribeLocalEvent<RCDComponent, RCDDoAfterEvent>(OnDoAfter);
        SubscribeLocalEvent<RCDComponent, DoAfterAttemptEvent<RCDDoAfterEvent>>(OnDoAfterAttempt);
        SubscribeLocalEvent<RCDComponent, RCDSystemMessage>(OnRCDSystemMessage);
        SubscribeNetworkEvent<RCDConstructionGhostRotationEvent>(OnRCDconstructionGhostRotationEvent);
        // Starlight Start
        SubscribeLocalEvent<RCDComponent, ComponentStartup>(OnStartup);
        SubscribeNetworkEvent<RCDConstructionGhostFlipEvent>(OnRCDConstructionGhostFlipEvent);
        SubscribeNetworkEvent<RPDEyeRotationEvent>(OnRPDEyeRotationEvent);
        SubscribeLocalEvent<RCDComponent, GetVerbsEvent<UtilityVerb>>(OnGetUtilityVerb);
        SubscribeLocalEvent<RCDComponent, GetVerbsEvent<AlternativeVerb>>(OnGetAlternativeVerb);
        // Starlight End
    }

    #region Event handling

    private void OnMapInit(EntityUid uid, RCDComponent component, MapInitEvent args)
    {
        // On init, set the RCD to its first available recipe
        if (component.AvailablePrototypes.Count > 0)
        {
            // Starlight edit Start: RPD
            if (component.IsRpd)
                component.ProtoId = "PipeStraight";
            else
                component.ProtoId = component.AvailablePrototypes.ElementAt(0);
            // Starlight edit End: RPD
            Dirty(uid, component);

            return;
        }

        // The RCD has no valid recipes somehow? Get rid of it
        QueueDel(uid);
    }

    // Starlight Start: RPD
    private void OnStartup(EntityUid uid, RCDComponent component, ComponentStartup args)
    {
        UpdateCachedPrototype(uid, component);
        Dirty(uid, component);

        return;
    }
    // Starlight End: RPD

    private void OnRCDSystemMessage(EntityUid uid, RCDComponent component, RCDSystemMessage args)
    {
        // Exit if the RCD doesn't actually know the supplied prototype
        if (!component.AvailablePrototypes.Contains(args.ProtoId))
            return;

        if (!ProtoMan.Resolve<RCDPrototype>(args.ProtoId, out var prototype))
            return;

        // Set the current RCD prototype to the one supplied
        component.ProtoId = args.ProtoId;
        UpdateCachedPrototype(uid, component); // Starlight: RPD

        _adminLogger.Add(LogType.RCD, LogImpact.Low, $"{args.Actor} set RCD mode to: {prototype.Mode} : {prototype.Prototype}");

        Dirty(uid, component);
    }

    private void OnExamine(EntityUid uid, RCDComponent component, ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        // Starlight edit Start
        UpdateCachedPrototype(uid, component);
        var prototype = component.CachedPrototype;
        // Starlight edit End

        // KS14 start: resolve nested construction names in the response's culture
        string msg;
        if (prototype.Mode == RcdMode.ConstructTile || prototype.Mode == RcdMode.ConstructObject)
        {
            msg = Loc.GetString("rcd-component-examine-build-details", ("name", GetLocalizedConstructionName(prototype)));
        }
        else
        {
            msg = Loc.GetString("rcd-component-examine-mode-details", ("mode", Loc.GetString(prototype.SetName)));
        }
        // KS14 end

        args.PushMarkup(msg);

        // Starlight Start
        if (component.IsRpd || component.IsRPLD /* KS14: RPLD gets layer modes too */)
        {
            var modeLoc = $"rcd-rpd-mode-{component.CurrentMode.ToString().ToLowerInvariant()}";
            args.PushMarkup(Loc.GetString("rcd-component-examine-rpd-mode", ("mode", Loc.GetString(modeLoc))));
        }
    }

    private void OnRPDEyeRotationEvent(RPDEyeRotationEvent ev, EntitySessionEventArgs session)
    {
        var uid = GetEntity(ev.NetEntity);

        if (session.SenderSession.AttachedEntity is not { } player)
            return;

        if (_hands.GetActiveItem(player) != uid)
            return;

        if (!TryComp<RCDComponent>(uid, out var rcd))
            return;

        // Update the layer if different
        if (rcd.LastKnownEyeRotation != ev.EyeRotation)
        {
            rcd.LastKnownEyeRotation = ev.EyeRotation;
            Dirty(uid, rcd); // KS14: confirm the accepted rotation so the client stops resending it
        }
    }

    private void OnGetUtilityVerb(EntityUid uid, RCDComponent component, GetVerbsEvent<UtilityVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !(component.IsRpd || component.IsRPLD /* KS14: RPLD gets layer modes too */))
            return;

        var verb = new UtilityVerb
        {
            Act = () => SwitchPipeMode(uid, component, args.User),
            Text = Loc.GetString("rcd-verb-switch-mode"),
            Icon = new SpriteSpecifier.Texture(new ResPath("/Textures/Interface/VerbIcons/settings.svg.192dpi.png")),
            Impact = LogImpact.Low
        };

        args.Verbs.Add(verb);
    }

    private void OnGetAlternativeVerb(EntityUid uid, RCDComponent component, GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !(component.IsRpd || component.IsRPLD /* KS14: RPLD gets layer modes too */) || !args.Using.HasValue)
            return;

        // Only show when alt-clicking the RPD itself (args.Using is the held item)
        if (args.Using.Value != uid)
            return;

        var verb = new AlternativeVerb
        {
            Act = () => SwitchPipeMode(uid, component, args.User),
            Text = Loc.GetString("rcd-verb-switch-mode"),
            Icon = new SpriteSpecifier.Texture(new ResPath("/Textures/Interface/VerbIcons/settings.svg.192dpi.png")),
            Impact = LogImpact.Low
        };

        args.Verbs.Add(verb);
        // Starlight End
    }

    private void OnAfterInteract(EntityUid uid, RCDComponent component, AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach)
            return;

        // KS14 Start
        if (_speczoneSystem.AttemptInterfere(uid, userUid: args.User, predicted: true))
            return;
        // KS14 End

        var user = args.User;
        // KS14 start: a tile laid in a hole in a grid standing on a planet goes on that grid, not the ground. Only tiles: an
        // object or deconstruction aimed at the ground beside a grid is meant for the ground.
        /* var location = args.ClickLocation; */
        var location = component.CachedPrototype.Mode == RcdMode.ConstructTile
            ? _ksBuildGrid.PreferAttachedGrid(args.ClickLocation)
            : args.ClickLocation;
        // KS14 end
        var prototype = component.CachedPrototype; // Starlight Edit: ProtoMan.Index(component.ProtoId) -> component.CachedPrototype

        // Initial validity checks
        if (!location.IsValid(EntityManager))
            return;

        // Get grid corresponding to user's click location.
        // If that doesn't exist, try using the one they're standing on.
        // In the future we might want to also check adjacent spaces for grids,
        // in case the user is floating in space for whatever reason.
        var clickGridUid = _transform.GetGrid(location);
        var userGridUid = _transform.GetGrid(user);
        var gridUid = clickGridUid.HasValue ? clickGridUid : userGridUid;

        if (!TryComp<MapGridComponent>(gridUid, out var mapGrid))
        {
            _popup.PopupClient(KsPopupMessage.Create /* KS14: localize popups on the recipient */("rcd-component-no-valid-grid"), uid, user);
            return;
        }
        var tile = _mapSystem.GetTileRef(gridUid.Value, mapGrid, location);
        var position = _mapSystem.TileIndicesFor(gridUid.Value, mapGrid, location);

        // Starlight Start
        var currentLayer = AtmosPipeLayer.Primary; // KS14: layer for this operation, not shared system state
        if ((component.IsRpd || component.IsRPLD /* KS14: RPLD layer placement */) && prototype.HasLayers)
        {
            var tileSize = mapGrid.TileSize;
            var tileCenter = new Vector2(tile.X + tileSize / 2f, tile.Y + tileSize / 2f); // KS14: always float division
            var mouseCoordsDiff = location /* KS14: args.ClickLocation -> location, in the same grid's frame as tile */.Position - tileCenter; // KS14: tileCenter already includes the half tile
            var mouseDeadzoneRadius = 0.25f;

            currentLayer = AtmosPipeLayer.Primary;

            switch (component.CurrentMode)
            {
                case RpdMode.Primary:
                    currentLayer = AtmosPipeLayer.Primary;
                    break;

                case RpdMode.Secondary:
                    currentLayer = AtmosPipeLayer.Secondary;
                    break;

                case RpdMode.Tertiary:
                    currentLayer = AtmosPipeLayer.Tertiary;
                    break;

                case RpdMode.Free:
                    // Only use mouse direction in Free mode
                    if (mouseCoordsDiff.Length() > mouseDeadzoneRadius && component.LastKnownEyeRotation.HasValue)
                    {
                        var gridRotation = _transform.GetWorldRotation(gridUid.Value);
                        var angle = new Angle(mouseCoordsDiff);
                        var eyeRotation = new Angle(component.LastKnownEyeRotation.Value);
                        var direction = (angle + eyeRotation + gridRotation + Math.PI / 2).GetCardinalDir();

                        currentLayer = (direction == Direction.North || direction == Direction.East)
                            ? AtmosPipeLayer.Secondary
                            : AtmosPipeLayer.Tertiary;
                    }
                    break;
            }
        }
        // Starlight End

        if (!IsRCDOperationStillValid(uid, component, gridUid.Value, mapGrid, tile, position, args.Target, args.User, pipeLayer: currentLayer))
            return;

        if (!_net.IsServer)
            return;

        // Get the starting cost, delay, and effect from the prototype
        var cost = prototype.Cost;
        var delay = prototype.Delay;
        var effectPrototype = prototype.Effect;

        #region: Operation modifiers

        // Deconstruction modifiers
        switch (prototype.Mode)
        {
            case RcdMode.Deconstruct:

                // Deconstructing an object
                if (args.Target != null)
                {
                    if (TryComp<RCDDeconstructableComponent>(args.Target, out var destructible))
                    {
                        cost = destructible.Cost;
                        delay = destructible.Delay;
                        effectPrototype = destructible.Effect;
                    }
                }

                // Deconstructing a tile
                else
                {
                    var deconstructedTile = _mapSystem.GetTileRef(gridUid.Value, mapGrid, location);
                    var protoName = !_turf.IsSpace(deconstructedTile) ? _deconstructTileProto : _deconstructLatticeProto;

                    if (ProtoMan.Resolve(protoName, out var deconProto))
                    {
                        cost = deconProto.Cost;
                        delay = deconProto.Delay;
                        effectPrototype = deconProto.Effect;
                    }
                }

                break;

            case RcdMode.ConstructTile:

                // If replacing a tile, make the construction instant
                var contructedTile = _mapSystem.GetTileRef(gridUid.Value, mapGrid, location);

                if (!contructedTile.Tile.IsEmpty)
                {
                    delay = _instantConstructionDelay;
                    effectPrototype = _instantConstructionFx;
                }

                break;
        }

        #endregion

        KsApplyInstant(component, prototype, args.Target, user, ref delay, ref effectPrototype); // KS14: instant RCDs

        // Try to start the do after
        var effect = Spawn(effectPrototype, _mapSystem.ToCenterCoordinates(tile, mapGrid));
        var ev = new RCDDoAfterEvent(
            GetNetCoordinates(location),
            GetNetEntity(gridUid.Value),
            component.ConstructionDirection,
            component.ProtoId,
            currentLayer, // KS14: carry the layer with the operation
            cost,
            GetNetEntity(effect));
        var doAfterArgs = new DoAfterArgs(EntityManager, user, delay, ev, uid, target: args.Target, used: uid)
        {
            NeedHand = true,
            BreakOnDamage = true,
            BreakOnHandChange = true,
            BreakOnMove = true,
            AttemptFrequency = AttemptFrequency.EveryTick,
            CancelDuplicate = false,
            BlockDuplicate = false
        };

        args.Handled = true;

        if (!_doAfter.TryStartDoAfter(doAfterArgs))
            QueueDel(effect);
    }

    private void OnDoAfterAttempt(EntityUid uid, RCDComponent component, DoAfterAttemptEvent<RCDDoAfterEvent> args)
    {
        if (args.Event?.DoAfter?.Args == null)
            return;

        // Exit if the RCD prototype has changed
        if (component.ProtoId != args.Event.StartingProtoId)
        {
            args.Cancel();
            return;
        }

        // Ensure the RCD operation is still valid
        var gridUid = GetEntity(args.Event.TargetGridId);

        if (!TryComp<MapGridComponent>(gridUid, out var mapGrid))
        {
            args.Cancel();
            return;
        }

        var location = GetCoordinates(args.Event.Location);
        var tile = _mapSystem.GetTileRef(gridUid, mapGrid, location);
        var position = _mapSystem.TileIndicesFor(gridUid, mapGrid, location);

        if (!IsRCDOperationStillValid(uid, component, gridUid, mapGrid, tile, position, args.Event.Direction, args.Event.Target, args.Event.User, pipeLayer: args.Event.PipeLayer /* KS14: layer carried by the do-after */))
            args.Cancel();
    }

    private void OnDoAfter(EntityUid uid, RCDComponent component, RCDDoAfterEvent args)
    {
        if (args.Cancelled)
        {
            // Delete the effect entity if the do-after was cancelled (server-side only)
            if (_net.IsServer)
                QueueDel(GetEntity(args.Effect));
            return;
        }

        if (args.Handled)
            return;

        args.Handled = true;

        var gridUid = GetEntity(args.TargetGridId);

        if (!TryComp<MapGridComponent>(gridUid, out var mapGrid))
            return;

        var location = GetCoordinates(args.Location);
        var tile = _mapSystem.GetTileRef(gridUid, mapGrid, location);
        var position = _mapSystem.TileIndicesFor(gridUid, mapGrid, location);

        // Ensure the RCD operation is still valid
        if (!IsRCDOperationStillValid(uid, component, gridUid, mapGrid, tile, position, args.Direction, args.Target, args.User, pipeLayer: args.PipeLayer /* KS14: layer carried by the do-after */))
        {
            return;
        }

        // Finalize the operation (this should handle prediction properly)
        FinalizeRCDOperation(uid, component, gridUid, mapGrid, tile, position, args.Direction, args.PipeLayer /* KS14: layer carried by the do-after */, args.Target, args.User);

        // Play audio and consume charges
        _audio.PlayPredicted(component.SuccessSound, uid, args.User);
        // Goobstation - start
        var prototype = ProtoMan.Index(component.ProtoId);
        if (prototype.Mode == RcdMode.Deconstruct) // on decon, return half the cost
            _sharedCharges.AddCharges(uid, GetRefundedCost(args.Cost));
        else
            _sharedCharges.AddCharges(uid, -args.Cost);
        // Goobstation - end
    }

    // Goobstation
    /// <summary>
    ///     Returns, given the cost taken to construct something,
    ///         how many charges should be refunded after deconstructing it.
    /// </summary>
    public static int GetRefundedCost(int cost) => cost / DeconstructCostReturnDivisor;

    private void OnRCDconstructionGhostRotationEvent(RCDConstructionGhostRotationEvent ev, EntitySessionEventArgs session)
    {
        var uid = GetEntity(ev.NetEntity);

        // Determine if player that send the message is carrying the specified RCD in their active hand
        if (session.SenderSession.AttachedEntity is not { } player)
            return;

        if (_hands.GetActiveItem(player) != uid)
            return;

        if (!TryComp<RCDComponent>(uid, out var rcd))
            return;

        // Update the construction direction
        rcd.ConstructionDirection = ev.Direction;
        Dirty(uid, rcd);
    }

    // Starlight Start: RPD
    private void OnRCDConstructionGhostFlipEvent(RCDConstructionGhostFlipEvent ev, EntitySessionEventArgs session)
    {
        var uid = GetEntity(ev.NetEntity);

        if (session.SenderSession.AttachedEntity is not { } player)
            return;

        if (_hands.GetActiveItem(player) != uid)
            return;

        if (!TryComp<RCDComponent>(uid, out var rcd))
            return;

        rcd.UseMirrorPrototype = ev.UseMirrorPrototype;
        Dirty(uid, rcd);
    }

    private void SwitchPipeMode(EntityUid uid, RCDComponent component, EntityUid? user = null)
    {
        if (!component.IsRpd && !component.IsRPLD /* KS14: RPLD layer modes */)
            return;

        // Cycle through modes
        component.CurrentMode = component.CurrentMode switch
        {
            RpdMode.Primary => RpdMode.Secondary,
            RpdMode.Secondary => RpdMode.Tertiary,
            RpdMode.Tertiary => RpdMode.Free,
            RpdMode.Free => RpdMode.Primary,
            _ => RpdMode.Free
        };

        Dirty(uid, component);

        if (user != null)
            _audio.PlayPredicted(component.SoundSwitchMode, uid, user.Value);
        // Starlight End: RPD
    }

    #endregion

    #region Entity construction/deconstruction rule checks

    public bool IsRCDOperationStillValid(EntityUid uid, RCDComponent component, EntityUid gridUid, MapGridComponent mapGrid, TileRef tile, Vector2i position, EntityUid? target, EntityUid user, bool popMsgs = true, AtmosPipeLayer? pipeLayer = null /* KS14: layer being previewed/placed */)
    {
        UpdateCachedPrototype(uid, component); // Starlight
        return IsRCDOperationStillValid(uid, component, gridUid, mapGrid, tile, position, component.ConstructionDirection, target, user, popMsgs, pipeLayer);
    }

    public bool IsRCDOperationStillValid(EntityUid uid, RCDComponent component, EntityUid gridUid, MapGridComponent mapGrid, TileRef tile, Vector2i position, Direction direction, EntityUid? target, EntityUid user, bool popMsgs = true, AtmosPipeLayer? pipeLayer = null /* KS14: layer being previewed/placed */)
    {
        var prototype = ProtoMan.Index(component.ProtoId);

        if (KsIsInNoBuildZone(uid, gridUid, mapGrid, position, target, user, popMsgs)) // KS14: no-build zones, such as spawn areas, and grids whose tiles are locked
            return false;

        // Check that the RCD has enough ammo to get the job done
        var charges = _sharedCharges.GetCurrentCharges(uid);

        // Both of these were messages were suppose to be predicted, but HasInsufficientCharges wasn't being checked on the client for some reason?
        if (charges == 0 && prototype.Cost > 0 /* KS14: free builds work with an empty RCD */)
        {
            if (popMsgs)
                _popup.PopupClient(KsPopupMessage.Create /* KS14: localize popups on the recipient */("rcd-component-no-ammo-message"), uid, user);

            return false;
        }

        if (prototype.Cost > charges)
        {
            if (popMsgs)
                _popup.PopupClient(KsPopupMessage.Create /* KS14: localize popups on the recipient */("rcd-component-insufficient-ammo-message"), uid, user);

            return false;
        }

        // Exit if the target / target location is obstructed
        var unobstructed = (target == null)
            ? _interaction.InRangeUnobstructed(user, _mapSystem.GridTileToWorld(gridUid, mapGrid, position), popup: popMsgs)
            : _interaction.InRangeUnobstructed(user, target.Value, popup: popMsgs);

        if (!unobstructed)
            return false;

        // Return whether the operation location is valid
        switch (prototype.Mode)
        {
            case RcdMode.ConstructTile:
            case RcdMode.ConstructObject:
                return IsConstructionLocationValid(uid, component, gridUid, mapGrid, tile, position, direction, user, popMsgs, pipeLayer); // KS14: pipeLayer
            case RcdMode.Deconstruct:
                return IsDeconstructionStillValid(uid, component, tile, target, user, popMsgs); // Starlight Edit: Added ``component``
        }

        return false;
    }

    private bool IsConstructionLocationValid(EntityUid uid, RCDComponent component, EntityUid gridUid, MapGridComponent mapGrid, TileRef tile, Vector2i position, Direction direction, EntityUid user, bool popMsgs = true, AtmosPipeLayer? pipeLayer = null /* KS14: layer being previewed/placed */)
    {
        UpdateCachedPrototype(uid, component); // Starlight

        var prototype = component.CachedPrototype; // Starlight Edit: ProtoMan.Index(component.ProtoId) -> component.CachedPrototype

        // Check rule: Must build on empty tile
        if (prototype.ConstructionRules.Contains(RcdConstructionRule.MustBuildOnEmptyTile) && !tile.Tile.IsEmpty)
        {
            if (popMsgs)
                _popup.PopupClient(KsPopupMessage.Create /* KS14: localize popups on the recipient */("rcd-component-must-build-on-empty-tile-message"), uid, user);

            return false;
        }

        // Check rule: Must build on non-empty tile
        if (!prototype.ConstructionRules.Contains(RcdConstructionRule.CanBuildOnEmptyTile) && tile.Tile.IsEmpty)
        {
            if (popMsgs)
                _popup.PopupClient(KsPopupMessage.Create /* KS14: localize popups on the recipient */("rcd-component-cannot-build-on-empty-tile-message"), uid, user);

            return false;
        }

        // Check rule: Must place on subfloor
        if (prototype.ConstructionRules.Contains(RcdConstructionRule.MustBuildOnSubfloor) && !_turf.GetContentTileDefinition(tile).IsSubFloor)
        {
            if (popMsgs)
                _popup.PopupClient(KsPopupMessage.Create /* KS14: localize popups on the recipient */("rcd-component-must-build-on-subfloor-message"), uid, user);

            return false;
        }

        // Tile specific rules
        if (prototype.Mode == RcdMode.ConstructTile)
        {
            // Check rule: Tile placement is valid
            if (!_floors.CanPlaceTile(gridUid, mapGrid, tile.GridIndices, out var reason))
            {
                if (popMsgs)
                    _popup.PopupClient(reason, uid, user);

                return false;
            }

            var tileDef = _turf.GetContentTileDefinition(tile);

            // Check rule: Respect baseTurf and baseWhitelist
            if (prototype.Prototype != null && _tileDefMan.TryGetDefinition(prototype.Prototype, out var replacementDef))
            {
                var replacementContentDef = (ContentTileDefinition)replacementDef;

                if (replacementContentDef.BaseTurf != tileDef.ID && !replacementContentDef.BaseWhitelist.Contains(tileDef.ID))
                {
                    if (popMsgs)
                        _popup.PopupClient(KsPopupMessage.Create /* KS14: localize popups on the recipient */("rcd-component-cannot-build-on-empty-tile-message"), uid, user);

                    return false;
                }
            }

            // Check rule: Tiles can't be identical
            if (tileDef.ID == prototype.Prototype)
            {
                if (popMsgs)
                    _popup.PopupClient(KsPopupMessage.Create /* KS14: localize popups on the recipient */("rcd-component-cannot-build-identical-tile"), uid, user);

                return false;
            }

            // Ensure that all construction rules shared between tiles and object are checked before exiting here
            return true;
        }

        // Entity specific rules

        // Check rule: The tile is unoccupied
        var isWindow = prototype.ConstructionRules.Contains(RcdConstructionRule.IsWindow);
        var isCatwalk = prototype.ConstructionRules.Contains(RcdConstructionRule.IsCatwalk);
        // Starlight Start: RPLD
        var isPlumbingMachinePlacement = component.IsRPLD
            && prototype.Prototype != null
            && ProtoMan.TryIndex<EntityPrototype>(prototype.Prototype, out var constructionProto)
            && constructionProto.HasComponent<PlumbingConnectorAppearanceComponent>(_entityManager.ComponentFactory);
        // Starlight End: RPLD
        // KS14 start: liquid pumps may only go on an anchored whitelisted source's tile, one per source
        KsLiquidPumpComponent? liquidPumpComponent = null;
        var isLiquidPump = component.IsRPLD
            && prototype.Prototype != null
            && ProtoMan.TryIndex<EntityPrototype>(prototype.Prototype, out var liquidPumpProto)
            && liquidPumpProto.TryGetComponent(out liquidPumpComponent, _entityManager.ComponentFactory);
        var foundSource = false;
        // KS14 end
        // KS14 start: resolve the actual entity prototype and layer for pipe overlap checks
        var selectedLayer = pipeLayer ?? component.CurrentMode switch
        {
            RpdMode.Secondary => AtmosPipeLayer.Secondary,
            RpdMode.Tertiary => AtmosPipeLayer.Tertiary,
            _ => AtmosPipeLayer.Primary,
        };
        var constructionProtoId = ResolveConstructionPrototype(component, prototype, selectedLayer);
        NodeContainerComponent? constructionNodeContainer = null;
        var isPipePlacement = constructionProtoId != null
            && ProtoMan.TryIndex<EntityPrototype>(constructionProtoId, out var constructionEntityProto)
            && HasPipeNodes(constructionEntityProto, out constructionNodeContainer);

        if (isPipePlacement)
        {
            var rotation = GetConstructionRotation(uid, prototype, direction);
            foreach (var node in constructionNodeContainer!.Nodes.Values)
            {
                if (node is not IPipeNode pipeNode)
                    continue;

                var proposed = new PipeRestrictOverlapSystem.ProposedPipe(
                    pipeNode.Direction,
                    GetProposedPipeLayer(prototype, selectedLayer, pipeNode),
                    pipeNode.Kind,
                    rotation);

                var conflict = _pipeOverlap.CheckIfWouldConflict(gridUid, position, proposed);
                if (!Exists(conflict))
                    continue;

                // The RPD replaces a conflicting deconstructable pipe during placement.
                if (component.IsRpd && HasComp<RCDDeconstructableComponent>(conflict.Value))
                    continue;

                if (popMsgs)
                    _popup.PopupClient(KsPopupMessage.Create /* KS14: localize popups on the recipient */("rcd-component-cannot-build-on-occupied-tile-message"), uid, user);

                return false;
            }
        }
        // KS14 end
        _intersectingEntities.Clear();
        _lookup.GetLocalEntitiesIntersecting(gridUid, position, _intersectingEntities, -0.05f, LookupFlags.Uncontained);

        foreach (var ent in _intersectingEntities)
        {
            // KS14 start: liquid pump placement constraints
            if (isLiquidPump)
            {
                if (HasComp<KsLiquidPumpComponent>(ent))
                {
                    if (popMsgs)
                        _popup.PopupEntity(KsPopupMessage.Create("ks-liquid-pump-already-on-source"), uid, user);

                    return false;
                }

                if (Transform(ent).Anchored
                    && liquidPumpComponent != null
                    && _entityWhitelist.IsValid(liquidPumpComponent.SourceWhitelist, ent))
                    foundSource = true;
            }
            // KS14 end

            // If the entity is the exact same prototype as what we are trying to build, then block it.
            // This is to prevent spamming objects on the same tile (e.g. lights)
            if (!isPipePlacement /* KS14: pipes may share a tile unless their nodes overlap */ && prototype.Prototype != null && MetaData(ent).EntityPrototype?.ID == prototype.Prototype)
            {
                var isIdentical = true;

                if (prototype.AllowMultiDirection)
                {
                    var entDirection = Transform(ent).LocalRotation.GetCardinalDir();
                    if (entDirection != direction)
                        isIdentical = false;
                }

                if (isIdentical)
                {
                    if (popMsgs)
                        _popup.PopupClient(KsPopupMessage.Create /* KS14: localize popups on the recipient */("rcd-component-cannot-build-identical-entity"), uid, user);

                    return false;
                }
            }

            if (isWindow && HasComp<SharedCanBuildWindowOnTopComponent>(ent))
                continue;
            // Starlight Start: RPLD
            if (isPlumbingMachinePlacement && Transform(ent).Anchored && HasComp<PlumbingConnectorAppearanceComponent>(ent))
            {
                if (popMsgs)
                    _popup.PopupClient(KsPopupMessage.Create /* KS14: localize popups on the recipient */("rcd-component-cannot-build-on-occupied-tile-message"), uid, user);

                return false;
            }
            // Starlight End: RPLD
            if (isCatwalk && _tags.HasTag(ent, CatwalkTag))
            {
                if (popMsgs)
                    _popup.PopupClient(KsPopupMessage.Create /* KS14: localize popups on the recipient */("rcd-component-cannot-build-on-occupied-tile-message"), uid, user);

                return false;
            }

            if (prototype.CollisionMask != CollisionGroup.None && TryComp<FixturesComponent>(ent, out var fixtures))
            {
                // KS14 start: the source the liquid pump sits on must not block its placement
                if (isLiquidPump
                    && Transform(ent).Anchored
                    && liquidPumpComponent != null
                    && _entityWhitelist.IsValid(liquidPumpComponent.SourceWhitelist, ent))
                    continue;
                // KS14 end

                foreach (var fixture in fixtures.Fixtures.Values)
                {
                    // Continue if no collision is possible
                    if (!fixture.Hard || fixture.CollisionLayer <= 0 || (fixture.CollisionLayer & (int)prototype.CollisionMask) == 0)
                        continue;

                    // Continue if our custom collision bounds are not intersected
                    if (prototype.CollisionPolygon != null &&
                        !DoesCustomBoundsIntersectWithFixture(prototype.CollisionPolygon, component.ConstructionTransform, ent, fixture))
                        continue;

                    // Collision was detected
                    if (popMsgs)
                        _popup.PopupClient(KsPopupMessage.Create /* KS14: localize popups on the recipient */("rcd-component-cannot-build-on-occupied-tile-message"), uid, user);

                    return false;
                }
            }
        }

        // KS14 start: liquid pump must sit on an anchored whitelisted source
        if (isLiquidPump && !foundSource)
        {
            if (popMsgs)
                _popup.PopupEntity(KsPopupMessage.Create("ks-liquid-pump-must-be-on-source"), uid, user);

            return false;
        }
        // KS14 end

        return true;
    }

    private bool IsDeconstructionStillValid(EntityUid uid, RCDComponent component, TileRef tile, EntityUid? target, EntityUid user, bool popMsgs = true) // Starlight Edit: Added ``RCDComponent component``
    {
        // Attempt to deconstruct a floor tile
        if (target == null)
        {
            // Starlight Start: RPD/RPLD
            if (component.IsRpd || component.IsRPLD)
            {
                if (popMsgs)
                    _popup.PopupClient(KsPopupMessage.Create /* KS14: localize popups on the recipient */("rcd-component-deconstruct-target-not-on-whitelist-message"), uid, user);

                return false;
            }
            // Starlight End: RPD

            // The tile is empty
            if (tile.Tile.IsEmpty)
            {
                if (popMsgs)
                    _popup.PopupClient(KsPopupMessage.Create /* KS14: localize popups on the recipient */("rcd-component-nothing-to-deconstruct-message"), uid, user);

                return false;
            }

            // The tile has a structure sitting on it
            if (_turf.IsTileBlocked(tile, CollisionGroup.MobMask))
            {
                if (popMsgs)
                    _popup.PopupClient(KsPopupMessage.Create /* KS14: localize popups on the recipient */("rcd-component-tile-obstructed-message"), uid, user);

                return false;
            }

            // The tile cannot be destroyed
            var tileDef = _turf.GetContentTileDefinition(tile);

            if (tileDef.Indestructible)
            {
                if (popMsgs)
                    _popup.PopupClient(KsPopupMessage.Create /* KS14: localize popups on the recipient */("rcd-component-tile-indestructible-message"), uid, user);

                return false;
            }
        }

        // Attempt to deconstruct an object
        else
        {
            // Starlight Start: RPD/RPLD
            // The object is not in the RPD whitelist
            if (!TryComp<RCDDeconstructableComponent>(target, out var deconstructible) || !deconstructible.RpdDeconstructable && component.IsRpd || !deconstructible.RpldDeconstructable && component.IsRPLD)
            {
                if (popMsgs)
                    _popup.PopupClient(KsPopupMessage.Create /* KS14: localize popups on the recipient */("rcd-component-deconstruct-target-not-on-whitelist-message"), uid, user);

                return false;
            }
            // Starlight End: RPD/RPLD

            // The object is not in the whitelist
            if (!deconstructible.Deconstructable) // Starlight Edit: RPD - Removed ``TryComp<RCDDeconstructableComponent>(target, out var deconstructible) || !``
            {
                if (popMsgs)
                    _popup.PopupClient(KsPopupMessage.Create /* KS14: localize popups on the recipient */("rcd-component-deconstruct-target-not-on-whitelist-message"), uid, user);

                return false;
            }
        }

        return true;
    }

    #endregion

    #region Entity construction/deconstruction

    // KS14 start: shared construction prototype and layer resolution for validation and finalization
    private string? ResolveConstructionPrototype(RCDComponent component, RCDPrototype prototype, AtmosPipeLayer layer)
    {
        if (prototype.Prototype == null)
            return null;

        var proto = component.UseMirrorPrototype && !string.IsNullOrEmpty(prototype.MirrorPrototype)
            ? prototype.MirrorPrototype
            : prototype.Prototype;

        if ((component.IsRpd || component.IsRPLD) && prototype.HasLayers
            && ProtoMan.TryIndex<EntityPrototype>(proto, out var entityProto)
            && ProtoMan.TryGetVariantCollection<EntityPrototype>(entityProto, out var variants)
            && (int)layer < variants.Count)
        {
            proto = variants[(int)layer];
        }

        return proto;
    }

    private Angle GetConstructionRotation(EntityUid uid, RCDPrototype prototype, Direction direction)
    {
        return prototype.Rotation switch
        {
            RcdRotation.Fixed => Angle.Zero,
            RcdRotation.Camera => Transform(uid).LocalRotation,
            RcdRotation.User => direction.ToAngle(),
            _ => Angle.Zero,
        };
    }

    private static AtmosPipeLayer GetProposedPipeLayer(RCDPrototype prototype, AtmosPipeLayer selectedLayer, IPipeNode pipeNode)
    {
        // Layered variants are synced to the selected layer when spawned; fixed multi-layer devices keep per-node layers.
        return prototype.HasLayers ? selectedLayer : pipeNode.Layer;
    }

    private bool HasPipeNodes(EntityPrototype prototype, out NodeContainerComponent? nodeContainer)
    {
        if (!prototype.TryGetComponent<NodeContainerComponent>(out nodeContainer, _entityManager.ComponentFactory))
            return false;

        foreach (var node in nodeContainer.Nodes.Values)
        {
            if (node is IPipeNode)
                return true;
        }

        return false;
    }
    // KS14 end

    private void FinalizeRCDOperation(EntityUid uid, RCDComponent component, EntityUid gridUid, MapGridComponent mapGrid, TileRef tile, Vector2i position, Direction direction, AtmosPipeLayer layer /* KS14: layer carried by the operation */, EntityUid? target, EntityUid user)
    {
        if (!_net.IsServer)
            return;

        var prototype = component.CachedPrototype; // Starlight Edit: ProtoMan.Index(component.ProtoId) -> component.CachedPrototype

        if (prototype.Prototype == null)
            return;

        switch (prototype.Mode)
        {
            case RcdMode.ConstructTile:
                if (!_tileDefMan.TryGetDefinition(prototype.Prototype, out var tileDef))
                    return;

                _tile.ReplaceTile(tile, (ContentTileDefinition)tileDef, gridUid, mapGrid);
                _adminLogger.Add(LogType.RCD, LogImpact.High, $"{ToPrettyString(user):user} used RCD to set grid: {gridUid} {position} to {prototype.Prototype}");
                break;

            case RcdMode.ConstructObject:
                // Starlight edit Start: RPD
                var proto = ResolveConstructionPrototype(component, prototype, layer); // KS14: shared with validation, resolves layers via variant collection
                if (proto == null)
                    return;

                // Calculate rotation before spawn
                var rotation = GetConstructionRotation(uid, prototype, direction); // KS14: shared with validation

                // For RPD's, if overlapping existing pipe, replace the pipe
                if (component.IsRpd)
                {
                    // We need to know what the pipe *would* look like to check for overlaps
                    if (ProtoMan.TryIndex<EntityPrototype>(proto, out var pipeProto) &&
                        pipeProto.TryGetComponent<NodeContainerComponent>(out var nodeContainer, _entityManager.ComponentFactory))
                    {
                        // Check every node in the prototype to see if it overlaps something on the grid
                        foreach (var node in nodeContainer.Nodes.Values)
                        {
                            if (node is IPipeNode pipeNode)
                            {
                                var proposed = new PipeRestrictOverlapSystem.ProposedPipe(
                                    pipeNode.Direction,
                                    GetProposedPipeLayer(prototype, layer, pipeNode), // KS14: layered variants use the operation's layer
                                    pipeNode.Kind /* KS14: plumbing node separation */,
                                    rotation
                                );

                                // If there is a conflict, delete the old pipe first
                                var conflict = _pipeOverlap.CheckIfWouldConflict(gridUid, position, proposed);
                                if (Exists(conflict) && HasComp<RCDDeconstructableComponent>(conflict))
                                {
                                    _adminLogger.Add(LogType.RCD, LogImpact.Medium,
                                        $"{ToPrettyString(user):user} RPD replaced {ToPrettyString(conflict.Value)} at {position}");
                                    Del(conflict.Value);
                                    _audio.PlayPvs(component.SuccessSound, uid);
                                }
                            }
                        }
                    }
                }

                var entityCoords = _mapSystem.GridTileToLocal(gridUid, mapGrid, position);
                var mapCoords = new MapCoordinates(entityCoords.ToMapPos(EntityManager, _transform), entityCoords.GetMapId(EntityManager));

                var ent = Spawn(proto, mapCoords, rotation: rotation);
                // Starlight edit End: RPD

                KsMarkBuilt(component, ent, user); // KS14: instant RCDs remember who built what

                switch (prototype.Rotation)
                {
                    case RcdRotation.Fixed:
                        Transform(ent).LocalRotation = Angle.Zero;
                        break;
                    case RcdRotation.Camera:
                        Transform(ent).LocalRotation = Transform(uid).LocalRotation;
                        break;
                    case RcdRotation.User:
                        Transform(ent).LocalRotation = direction.ToAngle();
                        break;
                }

                // Starlight Start: RPLD - Re-anchor ducts after rotation is set.
                // PipeRestrictOverlap may have incorrectly unanchored because the final rotation wasn't applied yet at that point.
                if (component.IsRPLD && !Transform(ent).Anchored && HasComp<PipeRestrictOverlapComponent>(ent))
                    _transform.AnchorEntity(ent, Transform(ent));
                // Starlight End: RPLD

                _adminLogger.Add(LogType.RCD, LogImpact.High, $"{ToPrettyString(user):user} used RCD to spawn {ToPrettyString(ent)} at {position} on grid {gridUid}");
                break;

            case RcdMode.Deconstruct:

                if (target == null)
                {
                    // Deconstruct tile, don't drop tile as item
                    if (_tile.DeconstructTile(tile, spawnItem: false))
                        _adminLogger.Add(LogType.RCD, LogImpact.High, $"{ToPrettyString(user):user} used RCD to set grid: {gridUid} tile: {position} open to space");
                }
                else
                {
                    // Deconstruct object
                    _adminLogger.Add(LogType.RCD, LogImpact.High, $"{ToPrettyString(user):user} used RCD to delete {ToPrettyString(target):target}");
                    QueueDel(target);
                }

                break;
        }
    }

    #endregion

    #region Utility functions

    private bool DoesCustomBoundsIntersectWithFixture(PolygonShape boundingPolygon, Transform boundingTransform, EntityUid fixtureOwner, Fixture fixture)
    {
        var entXformComp = Transform(fixtureOwner);
        var entXform = new Transform(new(), entXformComp.LocalRotation);

        return boundingPolygon.ComputeAABB(boundingTransform, 0).Intersects(fixture.Shape.ComputeAABB(entXform, 0));
    }

    // Starlight Start: RPD
    public void UpdateCachedPrototype(EntityUid uid, RCDComponent component)
    {
        if (component.ProtoId.Id != component.CachedPrototype?.Prototype ||
            (component.CachedPrototype?.MirrorPrototype != null &&
             component.ProtoId.Id != component.CachedPrototype?.MirrorPrototype))
        {
            component.CachedPrototype = ProtoMan.Index(component.ProtoId);
        }
    }

    public RpdMode GetCurrentRpdMode(EntityUid uid, RCDComponent? component = null)
    {
        if (!Resolve(uid, ref component))
            return RpdMode.Free; // default to Free mode

        return component.CurrentMode;
    }
    // Starlight End: RPD

    #endregion
}

[Serializable, NetSerializable]
public sealed partial class RCDDoAfterEvent : DoAfterEvent
{
    [DataField(required: true)]
    public NetCoordinates Location { get; private set; }

    [DataField(required: true)]
    public NetEntity TargetGridId { get; private set; }

    [DataField]
    public Direction Direction { get; private set; }

    [DataField]
    public ProtoId<RCDPrototype> StartingProtoId { get; private set; }

    [DataField]
    public AtmosPipeLayer PipeLayer { get; private set; } // KS14: layer selected for this operation

    [DataField]
    public int Cost { get; private set; } = 1;

    [DataField("fx")]
    public NetEntity? Effect { get; private set; }

    private RCDDoAfterEvent() { }

    public RCDDoAfterEvent(
        NetCoordinates location,
        NetEntity targetGridId,
        Direction direction,
        ProtoId<RCDPrototype>
        startingProtoId,
        AtmosPipeLayer pipeLayer, // KS14: layer selected for this operation
        int cost,
        NetEntity? effect = null)
    {
        Location = location;
        TargetGridId = targetGridId;
        Direction = direction;
        StartingProtoId = startingProtoId;
        PipeLayer = pipeLayer;
        Cost = cost;
        Effect = effect;
    }

    public override DoAfterEvent Clone()
    {
        return this;
    }
}
