using Content.Client._KS14.Tgui.Windows.Fence;
using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared._RMC14.Vendors;
using Content.Shared.Inventory;
using Content.Shared.Localizations;
using Content.Shared.Stacks;

namespace Content.Client._KS14.Extraction.Scoring;

/// <summary>
///     Builds what the hatch's window shows from state the client already has: what the player carries
///         (<see cref="KsSharedRaidLootSystem.CollectCarried"/>, the same list the server checks a sale against), the loot
///         stamps, the hatch's rate and the player's scrip. Names and places in the player's language.
/// </summary>
public sealed class KsRaidSellHatchModelBuilder
{
    private readonly IEntityManager _entityManager;
    private readonly ContentLocalizationManager _contentLocalizationManager;
    private readonly KsSharedRaidLootSystem _lootSystem;
    private readonly KsSharedRaidSellPointSystem _sellPointSystem;
    private readonly InventorySystem _inventorySystem;
    private readonly List<KsRaidCarriedItem> _carried = new();

    public KsRaidSellHatchModelBuilder(IEntityManager entityManager, ContentLocalizationManager contentLocalizationManager)
    {
        _entityManager = entityManager;
        _contentLocalizationManager = contentLocalizationManager;
        _lootSystem = entityManager.System<KsSharedRaidLootSystem>();
        _sellPointSystem = entityManager.System<KsSharedRaidSellPointSystem>();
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
        var dropsContents = new HashSet<EntityUid>();
        var rows = new List<KsTguiSellHatchRowModel>();
        var hiddenCount = 0;

        foreach (var item in _carried)
        {
            EntityUid? parentRowUid = item.ParentUid is { } parentUid
                ? indents.ContainsKey(parentUid) ? parentUid : nearestRow.GetValueOrDefault(parentUid)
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
            rows.Add(new KsTguiSellHatchRowModel(item.Uid, parentRowUid, indent, NameOf(item.Uid), WhereOf(user, item),
                parentRowUid is { } namedUid ? EntityName(namedUid) : null, ownValue, null, false));
        }

        if (sellPointComponent == null)
            return new KsTguiSellHatchModel(rows, hiddenCount, sellRate, null);

        var sellPoint = new Entity<KsRaidSellPointComponent>(hatchUid, sellPointComponent);
        PriceRows(sellPoint, user, rows, dropsContents);
        return new KsTguiSellHatchModel(rows, hiddenCount, sellRate, Balance(user, sellPointComponent.PointsType));
    }

    /// <summary>
    ///     What the hatch pays for a sale of these items, by the sale's own sums
    ///         (<see cref="KsSharedRaidSellPointSystem.QuoteSale"/>), bonus included; null for a hatch without a sell point.
    /// </summary>
    public int? QuoteScrip(EntityUid hatchUid, EntityUid userUid, KsRaidSellPointComponent? sellPointComponent, IReadOnlyCollection<EntityUid> roots)
    {
        if (sellPointComponent == null)
            return null;

        return _sellPointSystem.QuoteSale(new Entity<KsRaidSellPointComponent>(hatchUid, sellPointComponent), userUid, roots).Scrip;
    }

    /// <summary>
    ///     Prices each row as a sale of it alone, with what it holds, by the sale's own sums
    ///         (<see cref="KsSharedRaidSellPointSystem.QuoteSale"/>): the price without the bounty, and what the bounty adds.
    /// </summary>
    private void PriceRows(Entity<KsRaidSellPointComponent> sellPoint, EntityUid userUid, List<KsTguiSellHatchRowModel> rows, HashSet<EntityUid> dropsContents)
    {
        for (var i = 0; i < rows.Count; i++)
        {
            var quote = _sellPointSystem.QuoteSale(sellPoint, userUid, [rows[i].Uid]);
            var hasBounty = quote.BonusScrip > 0;
            rows[i] = rows[i] with
            {
                Scrip = quote.Scrip - quote.BonusScrip,
                BountyScrip = hasBounty ? quote.BonusScrip : null,
                BountyColor = hasBounty ? quote.BonusColor : null,
                DropsContents = dropsContents.Contains(rows[i].Uid),
            };
        }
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
