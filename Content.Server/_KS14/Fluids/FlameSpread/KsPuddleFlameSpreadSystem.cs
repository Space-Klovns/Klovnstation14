using Content.Server.Fluids.EntitySystems;
using Content.Shared._KS14.Atmos.ChemicalFire;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.TileEffects;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Fluids.Components;
using Robust.Shared.Configuration;

namespace Content.Server._KS14.Fluids.FlameSpread;

/// <summary>
///     Flame running across a spill. A burning tile is an open flame to the puddles next to it, so anything an open flame
///         lights (<see cref="Content.Shared._KS14.TileEffects.Effects.CheckTemperatureTileEffect.LitByFlame"/>) catches
///         from its neighbour however cold it is, as fuel does, rather than waiting to be heated to its ignition point.
/// </summary>
/// <remarks>
///     Each tile-effect update, the flame reaches a few tiles out from every burning tile, through connected puddles a
///         flame can light. Anything else (water, foam, bare floor) stops it. How many tiles comes from the time since
///         the last update and the spread rate, with the fraction of a tile carried over, so how often puddles update
///         doesn't change how fast the flame moves.
/// </remarks>
public sealed partial class KsPuddleFlameSpreadSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private KsTileEffectSystem _tileEffectSystem = default!;
    [Dependency] private PuddleSystem _puddleSystem = default!;
    [Dependency] private SharedSolutionContainerSystem _solutionContainerSystem = default!;

    /// <summary>
    ///     <see cref="KsCCVars.AtmosFlameSpreadRate"/>.
    /// </summary>
    private float _flameSpreadRate;

    /// <summary>
    ///     Tiles the flame has earned but not yet moved, under one: the fraction left over from earlier updates.
    /// </summary>
    private float _flameSpreadProgress;

    private TimeSpan _lastFlameSpreadUpdate = TimeSpan.MinValue;

    private static readonly Vector2i[] FlameSpreadOffsets = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];

    /// <summary>
    ///     Hottest first, so that a flame reaching a tile already reached by a hotter one only has to go on from it if it
    ///         has more steps left.
    /// </summary>
    private static readonly Comparison<(Vector2i Tile, float Temperature)> HottestFirst =
        (a, b) => b.Temperature.CompareTo(a.Temperature);

    /// <summary>
    ///     The flame reaching each tile from burning tiles nearby, per grid, worked out at the start of each tile-effect
    ///         update. Only grids with fires on them are in it.
    /// </summary>
    private readonly Dictionary<EntityUid, Dictionary<Vector2i, SpreadFlame>> _spreadFlames = new();

    /// <summary>
    ///     The per-grid dictionaries of <see cref="_spreadFlames"/>, kept between updates rather than made anew for every
    ///         grid on every update.
    /// </summary>
    private readonly Stack<Dictionary<Vector2i, SpreadFlame>> _spreadFlamePool = new();

    private readonly List<(Vector2i Tile, float Temperature)> _burningTiles = new();
    private readonly Queue<(Vector2i Tile, int StepsLeft)> _flameSpreadQueue = new();

    /// <param name="Temperature">The hottest flame that reached the tile.</param>
    /// <param name="StepsLeft">
    ///     The most steps any flame at least as hot as the one now spreading had left on reaching it. Since flames spread
    ///         hottest first, every flame that reached it is at least as hot.
    /// </param>
    private record struct SpreadFlame(float Temperature, int StepsLeft);

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_configurationManager, KsCCVars.AtmosFlameSpreadRate, value => _flameSpreadRate = value, invokeImmediately: true);
    }

    /// <summary>
    ///     Spreads the flame for the time since this last ran. <see cref="PuddleSystem"/> calls it at the start of each
    ///         scheduled tile-effect update, for those effects to read with <see cref="GetFlameTemperature"/>.
    /// </summary>
    public void UpdateFlameSpread(TimeSpan curTime, TimeSpan tileEffectUpdateInterval)
    {
        foreach (var tileFlames in _spreadFlames.Values)
        {
            tileFlames.Clear();
            _spreadFlamePool.Push(tileFlames);
        }

        _spreadFlames.Clear();

        var steps = TakeEarnedSteps(curTime, tileEffectUpdateInterval);
        if (_flameSpreadRate <= 0f)
            return;

        var query = AllEntityQuery<ChemicalFireGridComponent>();
        while (query.MoveNext(out var gridUid, out var chemicalFireGridComponent))
        {
            if (chemicalFireGridComponent.Tiles.Count > 0 && _puddleSystem.TryGetCachedGridPuddles(gridUid, out var tilePuddles))
                SpreadFlamesOnGrid((gridUid, chemicalFireGridComponent), steps, tilePuddles);
        }
    }

    /// <summary>
    ///     The whole tiles the flame moves for the time since the last update, keeping the fraction for the next.
    /// </summary>
    private int TakeEarnedSteps(TimeSpan curTime, TimeSpan tileEffectUpdateInterval)
    {
        // At most two intervals' worth, so a long pause (a paused or lagging server) doesn't send it across a whole spill
        var elapsed = _lastFlameSpreadUpdate == TimeSpan.MinValue
            ? tileEffectUpdateInterval
            : curTime - _lastFlameSpreadUpdate;
        if (elapsed > tileEffectUpdateInterval * 2)
            elapsed = tileEffectUpdateInterval * 2;

        _lastFlameSpreadUpdate = curTime;

        if (_flameSpreadRate <= 0f)
        {
            _flameSpreadProgress = 0f;
            return 0;
        }

        _flameSpreadProgress += _flameSpreadRate * (float)elapsed.TotalSeconds;
        var steps = (int)MathF.Floor(_flameSpreadProgress);
        _flameSpreadProgress -= steps;
        return steps;
    }

    private void SpreadFlamesOnGrid(Entity<ChemicalFireGridComponent> grid, int steps, IReadOnlyDictionary<Vector2i, Entity<PuddleComponent>> tilePuddles)
    {
        CollectBurningTiles(grid.Comp);
        if (_burningTiles.Count == 0)
            return;

        if (!_spreadFlamePool.TryPop(out var tileFlames))
            tileFlames = new Dictionary<Vector2i, SpreadFlame>();

        _spreadFlames[grid.Owner] = tileFlames;

        // An update that earned no whole tile moves the flame nowhere new, but burning tiles still light each other.
        //      Without that, a puddle the flame lit while still cold would go out before the flame next moved.
        if (steps == 0)
        {
            HoldFlamesBetweenBurningTiles(grid.Comp, tilePuddles, tileFlames);
            return;
        }

        foreach (var (burningTile, flameTemperature) in _burningTiles)
            SpreadFlameFrom(burningTile, flameTemperature, steps, tilePuddles, tileFlames);
    }

    /// <summary>
    ///     Fills <see cref="_burningTiles"/> with the grid's burning tiles, each with its hottest fire.
    /// </summary>
    private void CollectBurningTiles(ChemicalFireGridComponent chemicalFireGridComponent)
    {
        _burningTiles.Clear();
        foreach (var (burningTile, tileFires) in chemicalFireGridComponent.Tiles)
        {
            var flameTemperature = 0f;
            foreach (var fire in tileFires.Fires.Values)
                flameTemperature = MathF.Max(flameTemperature, fire.Comp.Temperature);

            if (flameTemperature > 0f)
                _burningTiles.Add((burningTile, flameTemperature));
        }

        _burningTiles.Sort(HottestFirst);
    }

    private void SpreadFlameFrom(Vector2i burningTile, float flameTemperature, int steps,
        IReadOnlyDictionary<Vector2i, Entity<PuddleComponent>> tilePuddles, Dictionary<Vector2i, SpreadFlame> tileFlames)
    {
        _flameSpreadQueue.Clear();
        _flameSpreadQueue.Enqueue((burningTile, steps));

        while (_flameSpreadQueue.TryDequeue(out var entry))
        {
            if (entry.StepsLeft <= 0)
                continue;

            var stepsLeft = entry.StepsLeft - 1;
            foreach (var offset in FlameSpreadOffsets)
            {
                var tile = entry.Tile + offset;

                // Already reached by a flame at least as hot (all earlier ones are) with as many steps left or more:
                //      whatever this one could reach from here, that one already has.
                var reached = tileFlames.TryGetValue(tile, out var spreadFlame);
                if (reached && spreadFlame.StepsLeft >= stepsLeft)
                    continue;

                // A flame at least as hot has lit it already, so it can be lit; otherwise check this one can.
                if (!reached && !CanFlameLightTile(tile, flameTemperature, tilePuddles))
                    continue;

                tileFlames[tile] = new SpreadFlame(reached ? spreadFlame.Temperature : flameTemperature, stepsLeft);
                _flameSpreadQueue.Enqueue((tile, stepsLeft));
            }
        }
    }

    /// <summary>
    ///     Each burning tile lights the burning tiles next to it, and nothing else: what one step of spread does, minus
    ///         reaching any tile not already alight.
    /// </summary>
    private void HoldFlamesBetweenBurningTiles(ChemicalFireGridComponent chemicalFireGridComponent,
        IReadOnlyDictionary<Vector2i, Entity<PuddleComponent>> tilePuddles, Dictionary<Vector2i, SpreadFlame> tileFlames)
    {
        // Hottest first, so each tile keeps the hottest flame next to it
        foreach (var (burningTile, flameTemperature) in _burningTiles)
        {
            foreach (var offset in FlameSpreadOffsets)
            {
                var tile = burningTile + offset;
                if (tileFlames.ContainsKey(tile) ||
                    !chemicalFireGridComponent.Tiles.ContainsKey(tile) ||
                    !CanFlameLightTile(tile, flameTemperature, tilePuddles))
                    continue;

                tileFlames[tile] = new SpreadFlame(flameTemperature, StepsLeft: 0);
            }
        }
    }

    /// <summary>
    ///     Whether the tile has a puddle that an open flame this hot lights.
    /// </summary>
    private bool CanFlameLightTile(Vector2i tile, float flameTemperature, IReadOnlyDictionary<Vector2i, Entity<PuddleComponent>> tilePuddles)
    {
        return tilePuddles.TryGetValue(tile, out var puddle) &&
               _solutionContainerSystem.ResolveSolution(puddle.Owner, puddle.Comp.SolutionName, ref puddle.Comp.Solution, out var solution) &&
               _tileEffectSystem.CanBeLitByFlame(solution, flameTemperature);
    }

    /// <summary>
    ///     The temperature of flame reaching this puddle from a burning tile nearby, if any does.
    /// </summary>
    public float? GetFlameTemperature(EntityUid puddleUid)
    {
        if (!_puddleSystem.TryGetCachedPuddleTile(puddleUid, out var gridUid, out var tile) ||
            !_spreadFlames.TryGetValue(gridUid, out var tileFlames))
            return null;

        return tileFlames.TryGetValue(tile, out var spreadFlame) ? spreadFlame.Temperature : null;
    }
}
