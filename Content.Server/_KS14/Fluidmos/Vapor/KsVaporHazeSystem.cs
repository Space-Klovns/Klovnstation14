using System.Numerics;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Fluidmos;
using Content.Shared._KS14.Fluidmos.Vapor;
using Content.Shared.Atmos.Components;
using Robust.Shared.Configuration;
using Robust.Shared.GameStates;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Fluidmos.Vapor;

/// <summary>
///     Works out what the vapor in tile air looks like: a haze in its reagents' colors, thicker the more of it there is.
///         <see cref="KsVaporHazeSenderSystem"/> gives it to the players near it.
/// </summary>
/// <remarks>
///     Looks at the tiles <see cref="KsTileVaporSystem"/> handled since the last time, and again at every tile that has haze,
///         whose vapor may go in ways that wake nothing. So a grid without vapor is never looked at.
/// </remarks>
public sealed partial class KsVaporHazeSystem : EntitySystem
{
    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;
    [Dependency] private KsFluidmosPropertiesSystem _propertiesSystem = default!;
    [Dependency] private KsTileVaporSystem _tileVaporSystem = default!;
    [Dependency] private KsVaporHazeSenderSystem _senderSystem = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private EntityQuery<KsVaporHazeComponent> _hazeQuery = default!;

    private TimeSpan _nextUpdate;
    private TimeSpan _interval;
    private float _minimumUnits;
    private float _halfUnits;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_configurationManager, KsCCVars.AtmosVaporHazeInterval, value => _interval = TimeSpan.FromSeconds(Math.Clamp(value, 0f, 60f)), invokeImmediately: true);
        Subs.CVar(_configurationManager, KsCCVars.AtmosVaporHazeMinimumUnits, value => SetAmount(ref _minimumUnits, MathF.Max(value, 0f)), invokeImmediately: true);
        Subs.CVar(_configurationManager, KsCCVars.AtmosVaporHazeHalfUnits, value => SetAmount(ref _halfUnits, MathF.Max(value, 0.01f)), invokeImmediately: true);
    }

    private void SetAmount(ref float amount, float value)
    {
        amount = value;
        // Vapor that was too thin to see is not looked at again by itself.
        if (_tileVaporSystem.Enabled)
            _atmosphereSystem.KsWakeAllTileVapor();
    }

    /// <summary>
    ///     Only for replays: see <see cref="KsVaporHazeComponent"/>.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnGetState(Entity<KsVaporHazeComponent> entity, ref ComponentGetState args)
    {
        if (!args.ReplayState)
            return;

        if (args.FromTick <= entity.Comp.CreationTick)
        {
            args.State = new KsVaporHazeState(new(entity.Comp.Chunks));
            return;
        }

        var modified = new Dictionary<Vector2i, KsVaporHazeChunk>();
        foreach (var (index, chunk) in entity.Comp.Chunks)
        {
            if (chunk.LastUpdate >= args.FromTick)
                modified[index] = chunk;
        }

        args.State = new KsVaporHazeDeltaState(modified, new(entity.Comp.Chunks.Keys));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_gameTiming.CurTime < _nextUpdate)
            return;

        _nextUpdate = _gameTiming.CurTime + _interval;
        var query = AllEntityQuery<KsTileVaporComponent, GridAtmosphereComponent>();
        while (query.MoveNext(out var gridUid, out var vaporComponent, out var gridAtmosphereComponent))
        {
            UpdateGrid((gridUid, vaporComponent, gridAtmosphereComponent));
        }

        _senderSystem.SendUpdates();
    }

    private void UpdateGrid(Entity<KsTileVaporComponent, GridAtmosphereComponent> grid)
    {
        var changed = false;
        _hazeQuery.TryComp(grid.Owner, out var hazeComponent);
        if (hazeComponent != null)
            changed = UpdateHazyTiles((grid.Owner, hazeComponent), grid.Comp2);

        foreach (var tile in grid.Comp1.Handled)
        {
            var haze = GetHaze(grid.Comp2, tile, default);
            if (haze.IsClear)
                continue;

            hazeComponent ??= EnsureComp<KsVaporHazeComponent>(grid.Owner);
            changed |= AddHaze(hazeComponent, tile, haze);
        }

        grid.Comp1.Handled.Clear();
        if (changed)
            Dirty(grid.Owner, hazeComponent!);
    }

    /// <returns>Whether any changed.</returns>
    private bool UpdateHazyTiles(Entity<KsVaporHazeComponent> grid, GridAtmosphereComponent gridAtmosphereComponent)
    {
        var anyChanged = false;
        foreach (var (index, chunk) in grid.Comp.Chunks)
        {
            var clear = true;
            var changed = false;
            for (var i = 0; i < chunk.Tiles.Length; i++)
            {
                ref var tile = ref chunk.Tiles[i];
                if (tile.IsClear)
                    continue;

                var haze = GetHaze(gridAtmosphereComponent, chunk.GetTile(i), tile);
                changed |= !haze.Equals(tile);
                clear &= haze.IsClear;
                tile = haze;
            }

            if (changed)
                chunk.LastUpdate = _gameTiming.CurTick;

            if (clear)
                grid.Comp.Chunks.Remove(index);

            anyChanged |= changed;
        }

        return anyChanged;
    }

    /// <returns>Whether the tile had none yet. One that did is up to date.</returns>
    private bool AddHaze(KsVaporHazeComponent hazeComponent, Vector2i tile, KsVaporHazeTile haze)
    {
        var index = KsVaporHazeChunk.GetIndex(tile);
        if (!hazeComponent.Chunks.TryGetValue(index, out var chunk))
            hazeComponent.Chunks[index] = chunk = new KsVaporHazeChunk(index);

        ref var chunkTile = ref chunk.Tiles[chunk.GetTileIndex(tile)];
        if (!chunkTile.IsClear)
            return false;

        chunkTile = haze;
        chunk.LastUpdate = _gameTiming.CurTick;
        return true;
    }

    /// <param name="old">The tile's haze so far.</param>
    private KsVaporHazeTile GetHaze(GridAtmosphereComponent gridAtmosphereComponent, Vector2i tile, KsVaporHazeTile old)
    {
        if (!_tileVaporSystem.Enabled || _atmosphereSystem.KsGetTileFluid(gridAtmosphereComponent, tile) is not { } fluid)
            return default;

        var color = Vector4.Zero;
        var units = 0f;
        foreach (var (key, amount) in fluid.Reagents)
        {
            if (!(amount.Vapor > 0f) || !_propertiesSystem.TryGetProperties(key.Prototype, out var properties))
                continue;

            var reagentUnits = amount.Vapor / properties.MolesPerUnit;
            units += reagentUnits;
            color += properties.Color.RGBA * reagentUnits;
        }

        return units > _minimumUnits
            ? old.ChangeTo(new Color(color / units), 1f - MathF.Pow(2f, (_minimumUnits - units) / _halfUnits))
            : default;
    }
}
