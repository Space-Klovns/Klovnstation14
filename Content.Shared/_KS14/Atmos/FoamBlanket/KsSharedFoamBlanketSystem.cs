using Content.Shared.FixedPoint;
using Content.Shared.Temperature.HeatContainer;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Atmos.FoamBlanket;

/// <summary>
///     Lays foam blankets, keeps count of their foam, and keeps the per-grid foam blanket cache. Shared, so that a blanket
///         can be laid in prediction. What they do to fire is <see cref="KsSharedFoamSmotherSystem"/>'s, and to what lies
///         in them <see cref="KsInFoamSystem"/>'s.
/// </summary>
public abstract partial class KsSharedFoamBlanketSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private KsSharedFoamSmotherSystem _foamSmotherSystem = default!;
    [Dependency] private KsInFoamSystem _inFoamSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<KsFoamBlanketGridComponent> _blanketGridQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _mapGridQuery = default!;

    /// <summary>
    ///     The blanket on a tile, if there is one.
    /// </summary>
    public bool TryGetBlanket(EntityUid gridUid, Vector2i tile, out Entity<KsFoamBlanketComponent> blanket)
    {
        blanket = default;

        if (!_blanketGridQuery.TryComp(gridUid, out var gridComponent) ||
            !gridComponent.Tiles.TryGetValue(tile, out var blanketUid) ||
            !TryComp<KsFoamBlanketComponent>(blanketUid, out var blanketComponent) ||
            blanketComponent.DissolveEndTime != null)
            return false;

        blanket = (blanketUid, blanketComponent);
        return true;
    }

    /// <summary>
    ///     Whether any blanket, dissolving or not, is on the tile's cache.
    /// </summary>
    public bool IsTileRegistered(EntityUid gridUid, Vector2i tile)
        => _blanketGridQuery.TryComp(gridUid, out var gridComponent) && gridComponent.Tiles.ContainsKey(tile);

    /// <summary>
    ///     Whether the blanket has run out of foam and is dissolving away.
    /// </summary>
    public bool IsDissolving(Entity<KsFoamBlanketComponent> blanket)
        => blanket.Comp.DissolveEndTime != null;

    /// <summary>
    ///     Whether the blanket is the one on its tile's cache, which is what lets it act at all: smother what walks
    ///         onto it, and keep what touches it from burning. A dissolving blanket, one taken off its tile, and one
    ///         another blanket has replaced on the cache (the client's own, once the server's has arrived) are not.
    /// </summary>
    public bool IsActive(Entity<KsFoamBlanketComponent> blanket)
    {
        return blanket.Comp.DissolveEndTime == null &&
               blanket.Comp.LocalGridUid is { } gridUid &&
               _blanketGridQuery.TryComp(gridUid, out var gridComponent) &&
               gridComponent.Tiles.TryGetValue(blanket.Comp.LocalTile, out var registeredUid) &&
               registeredUid == blanket.Owner;
    }

    /// <summary>
    ///     Sets how much foam the blanket holds, keeping <see cref="KsFoamBlanketComponent.Heat"/>'s capacity in step at
    ///         the temperature it was: foam that drains or boils off takes its own share of the heat with it.
    /// </summary>
    protected void SetFoam(Entity<KsFoamBlanketComponent> blanket, float foam)
    {
        blanket.Comp.Foam = foam;
        if (foam > 0f)
            blanket.Comp.Heat = new HeatContainer(foam * blanket.Comp.SpecificHeat, blanket.Comp.Heat.Temperature);
    }

    /// <summary>
    ///     Energy, in joules, that boiling a unit of the blanket's foam takes: warming it from its temperature to its
    ///         boiling point, then its latent heat.
    /// </summary>
    public static float GetEnergyPerUnit(KsFoamBlanketComponent component)
        => component.SpecificHeat * MathF.Max(0f, component.BoilingPoint - component.Heat.Temperature) + component.LatentHeat;

    /// <summary>
    ///     Starts a blanket whose foam has run out dissolving. It leaves the tile's cache at once, so a new
    ///         blanket can be laid on the tile and chemfires are no longer kept out; it is removed after
    ///         <see cref="KsFoamBlanketComponent.DissolveDuration"/>.
    /// </summary>
    public void StartDissolving(Entity<KsFoamBlanketComponent> blanket)
    {
        if (blanket.Comp.DissolveEndTime != null)
            return;

        blanket.Comp.Foam = 0f;
        blanket.Comp.DissolveEndTime = _gameTiming.CurTime + blanket.Comp.DissolveDuration;
        Unregister(blanket);
        Dirty(blanket);
    }

    /// <summary>
    ///     Spawns a blanket the client lays ahead of the server and keeps until the server's arrives. Only the client
    ///         has such a thing; anywhere else it is the ordinary predicted spawn.
    /// </summary>
    protected virtual EntityUid SpawnPlaceholderBlanket(EntProtoId prototypeId, EntityCoordinates coordinates)
        => PredictedSpawnAttachedTo(prototypeId, coordinates);

    /// <summary>
    ///     A shot laying placeholders has crossed a tile that already has a blanket. If it is the client's own
    ///         placeholder, it now waits for this shot's server blanket as well as the earlier one's, so the client
    ///         restarts its expiry. Does nothing anywhere else.
    /// </summary>
    protected virtual void OnPlaceholderCrossed(Entity<KsFoamBlanketComponent> blanket)
    {
    }

    /// <summary>
    ///     Lays a blanket on a tile, or tops up the one already there, and smothers whatever is burning on it.
    /// </summary>
    /// <param name="availableFoam">Units of foam on offer; at most <see cref="KsFoamBlanketComponent.FoamPerTile"/> of it is used.</param>
    /// <param name="playSound">
    ///     Whether to play the smother sound. A client predicting a shot's blankets passes false: the server lays its
    ///         own through the vapor and plays the sizzle to everyone, the shooter included.
    /// </param>
    /// <param name="placeholder">
    ///     Whether a new blanket is the client's own placeholder rather than a predicted spawn: the client keeps it
    ///         until the server's blanket for the tile arrives, instead of losing it at the next state. See
    ///         <see cref="SpawnPlaceholderBlanket"/>. Only the client passes true.
    /// </param>
    /// <param name="temperature">
    ///     The temperature, in kelvin, of the foam being laid, which mixes into the blanket's heat in proportion to how
    ///         much is laid. <see cref="KsFoamBlanketComponent.DefaultTemperature"/> if not given.
    /// </param>
    /// <returns>The units of foam used, floored to the 0.01u a solution stores; zero if no blanket was laid.</returns>
    public float Deploy(EntProtoId prototypeId, TileRef tileRef, float availableFoam, bool playSound = true, bool placeholder = false, float? temperature = null)
    {
        var gridUid = tileRef.GridUid;
        var tile = tileRef.GridIndices;

        if (availableFoam <= 0f || !_mapGridQuery.TryComp(gridUid, out var mapGridComponent))
            return 0f;

        var coordinates = _mapSystem.GridTileToLocal(gridUid, mapGridComponent, tile);
        float used;

        if (TryGetBlanket(gridUid, tile, out var blanket))
        {
            used = TopUp(blanket, availableFoam, temperature);

            // Even when it is full and takes nothing: the server's vapor for this shot still lays foam here.
            if (placeholder)
                OnPlaceholderCrossed(blanket);
        }
        else
        {
            if (LayBlanket(prototypeId, (gridUid, mapGridComponent), tile, availableFoam, placeholder, temperature) is not { } laidBlanket)
                return 0f;

            blanket = laidBlanket;
            used = blanket.Comp.Foam;
        }

        // Smothers on a top-up as well: spraying a blanket again is how you put out what rolled back onto it.
        _foamSmotherSystem.Smother(blanket, gridUid, tile, coordinates, playSound);
        return used;
    }

    /// <summary>
    ///     Adds foam to a blanket already on its tile, as much as one pass may and it has room for.
    /// </summary>
    /// <returns>The units of foam used.</returns>
    private float TopUp(Entity<KsFoamBlanketComponent> blanket, float availableFoam, float? temperature)
    {
        var used = (float)FixedPoint2.New(MathF.Min(MathF.Min(availableFoam, blanket.Comp.FoamPerTile), blanket.Comp.MaxFoam - blanket.Comp.Foam));
        if (used <= 0f)
            return used;

        var laidHeat = new HeatContainer(used * blanket.Comp.SpecificHeat, temperature ?? blanket.Comp.DefaultTemperature);
        HeatContainerHelpers.MergeInto(ref blanket.Comp.Heat, ref laidHeat);
        blanket.Comp.Foam += used;
        Dirty(blanket);
        OnBlanketUpdated(blanket);
        return used;
    }

    /// <summary>
    ///     Lays a new blanket on a tile that has none, or returns null if there is too little foam for one.
    /// </summary>
    private Entity<KsFoamBlanketComponent>? LayBlanket(EntProtoId prototypeId,
        Entity<MapGridComponent> grid,
        Vector2i tile,
        float availableFoam,
        bool placeholder,
        float? temperature)
    {
        if (!ProtoMan.Index(prototypeId).TryComp<KsFoamBlanketComponent>(out var prototypeComponent, Factory))
        {
            Log.Error($"Foam blanket prototype {prototypeId} has no {nameof(KsFoamBlanketComponent)}.");
            return null;
        }

        var used = (float)FixedPoint2.New(MathF.Min(MathF.Min(availableFoam, prototypeComponent.FoamPerTile), prototypeComponent.MaxFoam));
        if (used < prototypeComponent.MinimumFoam)
            return null;

        var coordinates = _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tile);

        // The engine's predicted spawn: the server's blanket replaces the client's, and outlives it by a long way.
        var blanketUid = placeholder
            ? SpawnPlaceholderBlanket(prototypeId, coordinates)
            : PredictedSpawnAttachedTo(prototypeId, coordinates);
        if (!TryComp<KsFoamBlanketComponent>(blanketUid, out var blanketComponent))
        {
            Log.Error($"Foam blanket prototype {prototypeId} spawned an entity with no {nameof(KsFoamBlanketComponent)}.");
            PredictedDel(blanketUid);
            return null;
        }

        // Foam prototypes are anchored, so initialisation has usually already snapped the entity onto its tile;
        //     anchoring it a second time would double-register it in the snap grid cell.
        var transformComponent = EntityManager.TransformQuery.GetComponent(blanketUid);
        if (!transformComponent.Anchored)
            _transformSystem.AnchorEntity((blanketUid, transformComponent), grid, tile);

        blanketComponent.Foam = used;
        blanketComponent.Heat = new HeatContainer(used * blanketComponent.SpecificHeat, temperature ?? blanketComponent.DefaultTemperature);
        blanketComponent.NextUpdate = _gameTiming.CurTime + blanketComponent.UpdateInterval;
        Dirty(blanketUid, blanketComponent);
        return (blanketUid, blanketComponent);
    }

    /// <summary>
    ///     Called once a blanket has started up, and whenever its foam is handed new state; for the client to
    ///         redraw it. Only one subscription may take the startup event, so the client hooks in here.
    /// </summary>
    protected virtual void OnBlanketUpdated(Entity<KsFoamBlanketComponent> entity)
    {
    }

    [SubscribeLocalEvent]
    private void OnStartup(Entity<KsFoamBlanketComponent> entity, ref ComponentStartup args)
    {
        Register(entity);
        OnBlanketUpdated(entity);
    }

    [SubscribeLocalEvent]
    private void OnShutdown(Entity<KsFoamBlanketComponent> entity, ref ComponentShutdown args)
    {
        Unregister(entity);
    }

    /// <summary>
    ///     A blanket that changes parent is on another tile or grid, or on none, so its registration is redone.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnEntParentChanged(Entity<KsFoamBlanketComponent> entity, ref EntParentChangedMessage args)
    {
        // Deleting an entity detaches it first; its shutdown unregisters it.
        if (entity.Comp.LifeStage > ComponentLifeStage.Running || TerminatingOrDeleted(entity.Owner))
            return;

        Unregister(entity);
        Register(entity);
    }

    /// <summary>
    ///     A blanket is a skin on its tile. Once unanchored, which also happens when the tile under it turns to
    ///         space, it no longer smothers or keeps chemfires out, and the server removes it.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnAnchorStateChanged(Entity<KsFoamBlanketComponent> entity, ref AnchorStateChangedEvent args)
    {
        // Re-anchored: only passing through, on its way with its tile to the grid a split made of it.
        if (args.Anchored ||
            args.Reanchoring ||
            entity.Comp.LifeStage > ComponentLifeStage.Running ||
            TerminatingOrDeleted(entity.Owner))
            return;

        Unregister(entity);

        if (_netManager.IsServer)
            PredictedQueueDel(entity.Owner);
    }

    /// <summary>
    ///     Puts a blanket on its tile's cache, unless it is already dissolving.
    /// </summary>
    private void Register(Entity<KsFoamBlanketComponent> entity)
    {
        if (entity.Comp.DissolveEndTime != null)
            return;

        var transformComponent = Transform(entity);
        if (transformComponent.GridUid is not { } gridUid ||
            !_transformSystem.TryGetGridTilePosition((entity.Owner, transformComponent), out var tile))
            return;

        // Replacing rather than adding: one blanket per tile is kept by whoever lays them, and a stray duplicate
        //     must not wedge the cache.
        var tiles = EnsureComp<KsFoamBlanketGridComponent>(gridUid).Tiles;
        tiles.TryGetValue(tile, out var previousUid);

        var shouldReplacePrevious = !previousUid.IsValid() || previousUid == entity.Owner
            ? true
            : ShouldSupersedePreviousBlanket(previousUid, entity.Owner);

        if (shouldReplacePrevious)
            tiles[tile] = entity.Owner;

        entity.Comp.LocalGridUid = gridUid;
        entity.Comp.LocalTile = tile;

        if (shouldReplacePrevious && previousUid.IsValid() && previousUid != entity.Owner)
            OnBlanketSuperseded(previousUid);
    }

    /// <summary>
    ///     Whether a new blanket on a tile should retire the previous one from the cache. The client keeps its own
    ///         placeholders alive while another client placeholder is simply a later pass over the same tile.
    /// </summary>
    protected virtual bool ShouldSupersedePreviousBlanket(EntityUid previousUid, EntityUid newUid)
        => true;

    /// <summary>
    ///     Called when another blanket takes over a tile's cache entry from <paramref name="previousUid"/>, which
    ///         then stops acting. On the client, this is how its own placeholder gives way to the server's blanket.
    /// </summary>
    /// <remarks>
    ///     Can run during state application, as the server's blanket arrives, so an override must not destroy
    ///         contacts here (deleting a client-side entity does); defer that.
    /// </remarks>
    protected virtual void OnBlanketSuperseded(EntityUid previousUid)
    {
        _inFoamSystem.ReleaseOccupants(previousUid);
    }

    /// <summary>
    ///     Takes a blanket off its tile's cache, if it is still the one there.
    /// </summary>
    /// <remarks>
    ///     Also how the client drops a blanket that arrives dissolving, or starts to, since only the server calls
    ///         <see cref="StartDissolving"/>.
    /// </remarks>
    protected void Unregister(Entity<KsFoamBlanketComponent> entity)
    {
        if (entity.Comp.LocalGridUid is not { } gridUid)
            return;

        entity.Comp.LocalGridUid = null;
        _inFoamSystem.ReleaseOccupants(entity.Owner);

        // Only drop the entry if it is still ours: a new blanket may have been laid on the tile since.
        if (_blanketGridQuery.TryComp(gridUid, out var gridComponent) &&
            gridComponent.Tiles.TryGetValue(entity.Comp.LocalTile, out var registeredUid) &&
            registeredUid == entity.Owner)
            gridComponent.Tiles.Remove(entity.Comp.LocalTile);
    }
}
