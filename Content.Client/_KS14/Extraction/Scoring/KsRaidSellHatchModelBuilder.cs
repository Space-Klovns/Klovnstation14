using Content.Client._KS14.Tgui.Windows.Fence;
using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared._RMC14.Vendors;
using Content.Shared.Inventory;
using Content.Shared.Localizations;
using Content.Shared.Stacks;

namespace Content.Client._KS14.Extraction.Scoring;

/// <summary>
///     Builds what the hatch's window shows from state the client already has: what the player carries
///         (<see cref="SharedKsRaidLootSystem.CollectCarried"/>, the same list the server checks a sale against), the loot
///         stamps, the hatch's rate and the player's scrip. Names and places in the player's language.
/// </summary>
public sealed class KsRaidSellHatchModelBuilder
{
    private readonly IEntityManager _entityManager;
    private readonly ContentLocalizationManager _contentLocalizationManager;
    private readonly SharedKsRaidLootSystem _lootSystem;
    private readonly InventorySystem _inventorySystem;
    private readonly List<KsRaidCarriedItem> _carried = new();

    public KsRaidSellHatchModelBuilder(IEntityManager entityManager, ContentLocalizationManager contentLocalizationManager)
    {
        _entityManager = entityManager;
        _contentLocalizationManager = contentLocalizationManager;
        _lootSystem = entityManager.System<SharedKsRaidLootSystem>();
        _inventorySystem = entityManager.System<InventorySystem>();
    }

    public KsTguiSellHatchModel Build(EntityUid hatchUid, EntityUid? userUid, KsRaidSellPointComponent? sellPointComponent)
    {
        var sellRate = sellPointComponent?.SellRate;
        if (userUid is not { } user)
            return new KsTguiSellHatchModel([], 0, sellRate, null);

        _carried.Clear();
        _lootSystem.CollectCarried(user, _carried);

        // Each carried item's nearest listed ancestor: a row inside a listed bag sells with it.
        var nearestRow = new Dictionary<EntityUid, EntityUid?>(_carried.Count);
        var indents = new Dictionary<EntityUid, int>();
        var rowIndices = new Dictionary<EntityUid, int>();
        var subtreeValues = new List<double>();
        var dropsContents = new HashSet<EntityUid>();
        var rows = new List<KsTguiSellHatchRowModel>();
        var hiddenCount = 0;

        foreach (var item in _carried)
        {
            EntityUid? parentRowUid = item.ParentUid is { } parentUid
                ? rowIndices.ContainsKey(parentUid) ? parentUid : nearestRow.GetValueOrDefault(parentUid)
                : null;
            nearestRow[item.Uid] = parentRowUid;

            var ownValue = _lootSystem.GetSaleValue(item.Uid);
            if (ownValue <= 0)
            {
                hiddenCount++;
                if (parentRowUid is { } dropperUid)
                    dropsContents.Add(dropperUid);

                continue;
            }

            var indent = parentRowUid is { } rowParentUid ? indents[rowParentUid] + 1 : 0;
            indents[item.Uid] = indent;
            rowIndices[item.Uid] = rows.Count;
            subtreeValues.Add(ownValue);
            rows.Add(new KsTguiSellHatchRowModel(item.Uid, parentRowUid, indent, NameOf(item.Uid), WhereOf(user, item),
                parentRowUid is { } namedUid ? EntityName(namedUid) : null, ownValue, null, false));
        }

        // Parents come before what they hold, so walking back adds every row's value into the rows above it.
        for (var i = rows.Count - 1; i >= 0; i--)
        {
            if (rows[i].ParentRowUid is { } parentRowUid)
                subtreeValues[rowIndices[parentRowUid]] += subtreeValues[i];
        }

        var subtrees = SubtreesOf(rows, rowIndices);
        for (var i = 0; i < rows.Count; i++)
        {
            int? scrip = sellRate is { } rate ? (int) Math.Floor(subtreeValues[i] * rate) : null;
            var (bountyScrip, bountyColor) = sellRate is { } bountyRate
                ? BountyOf(hatchUid, user, subtreeValues[i], bountyRate, subtrees[i])
                : ((int?) null, (Color?) null);
            rows[i] = rows[i] with { Scrip = scrip, BountyScrip = bountyScrip, BountyColor = bountyColor, DropsContents = dropsContents.Contains(rows[i].Uid) };
        }

        return new KsTguiSellHatchModel(rows, hiddenCount, sellRate, Balance(user, sellPointComponent?.PointsType),
            soldUids => BonusValueFor(hatchUid, user, soldUids));
    }

    /// <summary>
    ///     Each row with what sells along with it: the items of the rows under it, itself first.
    /// </summary>
    private static List<EntityUid>[] SubtreesOf(List<KsTguiSellHatchRowModel> rows, Dictionary<EntityUid, int> rowIndices)
    {
        var subtrees = new List<EntityUid>[rows.Count];
        for (var i = 0; i < rows.Count; i++)
        {
            subtrees[i] = [];
        }

        for (var i = 0; i < rows.Count; i++)
        {
            int? ancestor = i;
            while (ancestor is { } ancestorIndex)
            {
                subtrees[ancestorIndex].Add(rows[i].Uid);
                ancestor = rows[ancestorIndex].ParentRowUid is { } parentUid ? rowIndices[parentUid] : null;
            }
        }

        return subtrees;
    }

    /// <summary>
    ///     What a sale of the row alone earns beyond its price, in whole scrip; null if the board wants nothing in it.
    /// </summary>
    private (int? Scrip, Color? Color) BountyOf(EntityUid hatchUid, EntityUid userUid, double value, float rate, List<EntityUid> subtree)
    {
        var bonusEvent = RaiseBonus(hatchUid, userUid, subtree);
        if (bonusEvent.BonusValue <= 0)
            return (null, null);

        var extra = (int) Math.Floor((value + bonusEvent.BonusValue) * rate) - (int) Math.Floor(value * rate);
        return extra > 0 ? (extra, bonusEvent.BonusColor) : (null, null);
    }

    /// <summary>
    ///     What the hatch would add to a sale of these items, asked as the sale asks it.
    /// </summary>
    private double BonusValueFor(EntityUid hatchUid, EntityUid userUid, IReadOnlyCollection<EntityUid> soldUids)
    {
        return RaiseBonus(hatchUid, userUid, soldUids).BonusValue;
    }

    private KsRaidGetSaleBonusEvent RaiseBonus(EntityUid hatchUid, EntityUid userUid, IReadOnlyCollection<EntityUid> soldUids)
    {
        var soldItems = new List<KsRaidSoldItem>(soldUids.Count);
        foreach (var soldUid in soldUids)
        {
            var units = _lootSystem.GetLoot(soldUid);
            if (units <= 0)
                continue;

            if (!_entityManager.TryGetComponent(soldUid, out MetaDataComponent? soldMetaData))
                continue;

            soldItems.Add(new KsRaidSoldItem(soldUid, soldMetaData.EntityPrototype?.ID,
                units, _lootSystem.GetUnitPrice(soldUid), _lootSystem.GetRaidIndex(soldUid)));
        }

        var bonusEvent = new KsRaidGetSaleBonusEvent(userUid, soldItems);
        _entityManager.EventBus.RaiseLocalEvent(hatchUid, ref bonusEvent);
        return bonusEvent;
    }

    private int? Balance(EntityUid userUid, string? pointsType)
    {
        if (pointsType == null || !_entityManager.TryGetComponent(userUid, out CMVendorUserComponent? vendorUserComponent))
            return null;

        return vendorUserComponent.ExtraPoints?.GetValueOrDefault(pointsType);
    }

    private string EntityName(EntityUid uid)
    {
        if (!_entityManager.TryGetComponent(uid, out MetaDataComponent? metaDataComponent))
            return string.Empty;

        return _contentLocalizationManager.GetLocalizedEntityName(uid, _entityManager, metaDataComponent.EntityName);
    }

    /// <summary>
    ///     The name, with the share that is loot for a stack only partly loot (picked up on the raid, merged into one's own).
    /// </summary>
    private string NameOf(EntityUid uid)
    {
        var name = EntityName(uid);
        if (!_entityManager.TryGetComponent(uid, out StackComponent? stackComponent))
            return name;

        var loot = _lootSystem.GetLoot(uid);
        return loot < stackComponent.Count
            ? Loc.GetString("ks-tgui-fence-hatch-partial-stack", ("name", name), ("loot", loot), ("count", stackComponent.Count))
            : name;
    }

    private string WhereOf(EntityUid userUid, KsRaidCarriedItem item)
    {
        if (item.InHand)
            return Loc.GetString("ks-tgui-fence-hatch-where-hands");

        if (item.ParentUid is { } parentUid)
            return Loc.GetString("ks-tgui-fence-hatch-where-in", ("container", EntityName(parentUid)));

        return item.SlotId is { } slotId && _inventorySystem.TryGetSlot(userUid, slotId, out var slotDefinition)
            ? Loc.GetString(slotDefinition.DisplayName)
            : string.Empty;
    }
}
