using System.Diagnostics.CodeAnalysis;
using Content.Shared._KS14.GroundEffect;
using Content.Shared.Fluids;
using Content.Shared.Fluids.Components;
using Content.Shared.Maps;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using DependencyAttribute = Robust.Shared.IoC.DependencyAttribute;

namespace Content.Client._KS14.GroundEffect;

/// <summary>
///     What ground a tile is: which <see cref="KsGroundEffectPrototype"/> anything moving over it throws up, and its
///         tint. Effects are handed out as small indices, which stay the same until a prototype reload.
/// </summary>
public sealed partial class KsGroundEffectLookupSystem : EntitySystem
{
    /// <summary>
    ///     The effect of any tile with a puddle on it, whatever the tile, tinted by the puddle.
    /// </summary>
    public static readonly ProtoId<KsGroundEffectPrototype> PuddleEffect = "KsGroundEffectPuddle";

    // Boxed once: the appearance data is keyed by Enum, and boxing it on every lookup would allocate.
    private static readonly Enum SolutionColorKey = PuddleVisuals.SolutionColor;

    [Dependency] private ITileDefinitionManager _tileDefinitionManager = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;
    [Dependency] private EntityQuery<PuddleComponent> _puddleQuery = default!;
    [Dependency] private EntityQuery<KsGroundEffectSourceComponent> _sourceQuery = default!;
    [Dependency] private EntityQuery<AppearanceComponent> _appearanceQuery = default!;

    /// <summary>
    ///     Every effect, densely, so a contact keeps a small index rather than a reference.
    /// </summary>
    private KsGroundEffectPrototype[] _effects = Array.Empty<KsGroundEffectPrototype>();

    /// <summary>
    ///     The effect index of each tile type id, or -1.
    /// </summary>
    private short[] _effectByTileId = Array.Empty<short>();

    /// <summary>
    ///     The effect index of each effect id, for <see cref="KsGroundEffectSourceComponent"/>s.
    /// </summary>
    private readonly Dictionary<string, short> _effectIndexById = new();

    private short _puddleEffect = -1;
    private bool _tablesDirty = true;

    /// <summary>
    ///     Whether a reload changes what the indices mean, so that none from before it may be kept.
    /// </summary>
    public static bool IsAffected(PrototypesReloadedEventArgs args)
    {
        return args.WasModified<KsGroundEffectPrototype>() || args.WasModified<ContentTileDefinition>();
    }

    [SubscribeLocalEvent]
    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (IsAffected(args))
            _tablesDirty = true;
    }

    /// <summary>
    ///     How many effects there are, so one more than the highest index.
    /// </summary>
    public int GetEffectCount()
    {
        EnsureTables();
        return _effects.Length;
    }

    /// <returns>False for an index that is no effect's, such as -1.</returns>
    public bool TryGetEffect(short index, [NotNullWhen(true)] out KsGroundEffectPrototype? effect)
    {
        effect = index >= 0 && index < _effects.Length ? _effects[index] : null;
        return effect != null;
    }

    /// <summary>
    ///     The effect index on a tile: an anchored <see cref="KsGroundEffectSourceComponent"/>'s (deep water) if there
    ///         is one, else a puddle's, else the tile's, else -1.
    /// </summary>
    /// <remarks>
    ///     One walk of the tile's anchored entities, a chunk lookup and a few component checks: call it when
    ///         something enters a tile, not every frame.
    /// </remarks>
    public short ResolveEffect(Entity<MapGridComponent> gridEntity, Vector2i tile, out Color tint)
    {
        EnsureTables();
        tint = Color.White;

        var puddleUid = EntityUid.Invalid;
        var anchored = _mapSystem.GetAnchoredEntities(gridEntity.Owner, gridEntity.Comp, tile);
        while (anchored.MoveNext(out var anchoredUid))
        {
            if (_sourceQuery.TryComp(anchoredUid.Value, out var sourceComponent))
            {
                if (_effectIndexById.TryGetValue(sourceComponent.Effect, out var sourceEffect))
                    return sourceEffect;

                continue;
            }

            if (_puddleEffect >= 0 && !puddleUid.IsValid() && _puddleQuery.HasComp(anchoredUid.Value))
                puddleUid = anchoredUid.Value;
        }

        if (puddleUid.IsValid())
        {
            if (_appearanceQuery.TryComp(puddleUid, out var appearanceComponent) &&
                _appearanceSystem.TryGetData<Color>(puddleUid, SolutionColorKey, out var color, appearanceComponent))
                tint = color.WithAlpha(1f);

            return _puddleEffect;
        }

        if (!_mapSystem.TryGetTile(gridEntity.Comp, tile, out var tileData) || tileData.TypeId >= _effectByTileId.Length)
            return -1;

        return _effectByTileId[tileData.TypeId];
    }

    /// <summary>
    ///     Builds the effect list and the tile lookup, the first time and after a reload.
    /// </summary>
    private void EnsureTables()
    {
        if (!_tablesDirty && _effectByTileId.Length == _tileDefinitionManager.Count)
            return;

        _tablesDirty = false;

        var effects = new List<KsGroundEffectPrototype>();
        var indexById = _effectIndexById;
        indexById.Clear();
        foreach (var effect in ProtoMan.EnumeratePrototypes<KsGroundEffectPrototype>())
        {
            indexById[effect.ID] = (short)effects.Count;
            effects.Add(effect);
        }

        _effects = effects.ToArray();
        _puddleEffect = indexById.TryGetValue(PuddleEffect, out var puddleIndex) ? puddleIndex : (short)-1;

        _effectByTileId = new short[_tileDefinitionManager.Count];
        Array.Fill(_effectByTileId, (short)-1);
        foreach (var definition in _tileDefinitionManager)
        {
            if (definition is not ContentTileDefinition { KsGroundEffect: { } effectId } ||
                definition.TileId >= _effectByTileId.Length)
                continue;

            if (indexById.TryGetValue(effectId, out var index))
                _effectByTileId[definition.TileId] = index;
            else
                Log.Error($"Tile '{definition.ID}' names unknown ground effect '{effectId}'.");
        }
    }
}
