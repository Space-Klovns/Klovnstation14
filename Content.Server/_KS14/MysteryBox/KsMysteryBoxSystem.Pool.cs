using System.Linq;
using Content.Shared._KS14.MysteryBox;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.MysteryBox;

/// <summary>
///     The mystery box's prize-pool query: builds and caches the pool of every item-like prototype for a box that
///         pools by component rather than by an explicit list.
/// </summary>
public sealed partial class KsMysteryBoxSystem
{
    private static readonly ProtoId<EntityCategoryPrototype> DoNotMapCategory = "DoNotMap";

    private readonly Dictionary<string, List<EntProtoId>> _queryPools = new();

    public override void Initialize()
    {
        base.Initialize();
        WarmQueryPools();
    }

    [SubscribeLocalEvent]
    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (args.WasModified<EntityPrototype>())
            _queryPools.Clear();
    }

    internal List<EntProtoId> GetPool(Entity<KsMysteryBoxComponent> entity)
    {
        if (entity.Comp.PrizeComponents.Count == 0)
            return entity.Comp.Prizes;

        var key = string.Join(',', entity.Comp.PrizeComponents.Keys.Order());
        if (!_queryPools.TryGetValue(key, out var pool))
        {
            pool = BuildPool(entity.Comp.PrizeComponents.Keys);
            _queryPools[key] = pool;
        }

        if (entity.Comp.ExcludedPrizes.Count == 0)
            return pool;

        var excludedPrizes = new HashSet<EntProtoId>(entity.Comp.ExcludedPrizes);
        return pool.Where(id => !excludedPrizes.Contains(id)).ToList();
    }

    /// <summary>
    ///     Pre-builds the query pool for every box prototype that uses one, so the first activation does not sweep every
    ///         entity prototype mid-round and hitch that tick.
    /// </summary>
    private void WarmQueryPools()
    {
        foreach (var entityPrototype in ProtoMan.EnumeratePrototypes<EntityPrototype>())
        {
            if (entityPrototype.Abstract
                || !entityPrototype.TryComp<KsMysteryBoxComponent>(out var box, Factory)
                || box.PrizeComponents.Count == 0)
                continue;

            var key = string.Join(',', box.PrizeComponents.Keys.Order());
            if (!_queryPools.ContainsKey(key))
                _queryPools[key] = BuildPool(box.PrizeComponents.Keys);
        }
    }

    private List<EntProtoId> BuildPool(IEnumerable<string> componentNames)
    {
        var required = componentNames.ToArray();
        var pool = new List<EntProtoId>();

        foreach (var entityPrototype in ProtoMan.EnumeratePrototypes<EntityPrototype>())
        {
            // The query pool is every item-like prototype, minus admin, debug, mapping and hidden-spawn-menu things.
            if (entityPrototype.Abstract || entityPrototype.HideSpawnMenu)
                continue;

            if (entityPrototype.Categories.Any(category => category.ID == DoNotMapCategory))
                continue;

            if (entityPrototype.ID.Contains("Admin") || entityPrototype.ID.Contains("Debug"))
                continue;

            // Sprite is a server-ignored component, so it never appears in proto.Components; ask the raw
            // prototype data instead, which keeps it. The prize must have an icon for the client to show.
            var prototypeData = ProtoMan.GetPrototypeData(entityPrototype);
            if (!prototypeData.ContainsKey("Sprite"))
                continue;

            var hasAll = true;
            foreach (var name in required)
            {
                if (!entityPrototype.Components.ContainsKey(name))
                {
                    hasAll = false;
                    break;
                }
            }

            if (!hasAll)
                continue;

            pool.Add(entityPrototype.ID);
        }

        return pool;
    }
}
