using Content.Shared._KS14.Klovnmed.ItemLimb;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Body;
using Content.Shared.Popups;
using Content.Shared.Rejuvenate;
using Robust.Shared.Containers;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Klovnmed;

/// <summary>
///     Used to regenerate limbs ig.
/// </summary>
public sealed partial class OrganRegenerationSystem : EntitySystem
{
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private BodyHierarchySystem _bodyHierarchySystem = default!;

    [Dependency] private EntityQuery<InitialBodyComponent> _initialBodyQuery = default!;
    [Dependency] private EntityQuery<BodyComponent> _bodyQuery = default!;
    [Dependency] private EntityQuery<KsItemLimbComponent> _itemLimbQuery = default!;

    private static readonly LocId PopupLocId = "ks-klovnmed-organ-regen-popup";

    [SubscribeLocalEvent]
    private void OnRejuvenate(Entity<InitialBodyComponent> entity, ref RejuvenateEvent args)
    {
        RegenerateForBody(entity!);
    }

    /// <summary>
    ///     Called on a body/organ to regenerate some number of organs and suborgans.
    /// </summary>
    /// <returns>List of organs re-generated.</returns>
    /// <param name="entity">Body/organ to regenerate organs on.</param>
    /// <param name="maxCount">Maximum number of organs to regenerate. Null to regen all possible organs.</param>
    /// <param name="categoryWhitelist">
    ///     If not null, only organs of these categories are regenerated. Organs of other categories are still looked
    ///         through for missing children, but a missing one is not regrown, so neither is anything under it.
    /// </param>
    public List<EntityUid>? RegenerateForBody(Entity<InitialBodyComponent?, BodyComponent?> entity, int? maxCount = null, IReadOnlySet<ProtoId<OrganCategoryPrototype>>? categoryWhitelist = null)
    {
        if (maxCount == 0)
            return null;

        if (!_initialBodyQuery.Resolve(entity.Owner, ref entity.Comp1) ||
            !_bodyQuery.Resolve(entity.Owner, ref entity.Comp2) ||
            !_containerSystem.TryGetContainer(entity.Owner, BodyHierarchySystem.ConstContainerId, out var container))
            return null;

        var list = new List<EntityUid>();
        foreach (var initialBodyPart in entity.Comp1.Organs)
        {
            AddOrgan((entity.Owner, entity.Comp2), container, initialBodyPart, list, categoryWhitelist, maxCount: ref maxCount);

            if (maxCount == 0)
                break;
        }

        return list;
    }

    private void AddOrgan(in Entity<BodyComponent> bodyEntity, BaseContainer parentOrganContainer, InitialBodyPart datum, List<EntityUid> spawnedUidList, IReadOnlySet<ProtoId<OrganCategoryPrototype>>? categoryWhitelist, ref int? maxCount)
    {
        // A limb something stands in for, as the foot under a spear leg, isn't missing.
        if (!_bodyHierarchySystem.HasOrganOrStandIn((bodyEntity.Owner, bodyEntity.Comp), datum.Category) &&
            (categoryWhitelist is null || categoryWhitelist.Contains(datum.Category)))
        {
            var spawnedUid = PredictedSpawn(datum.Entity);
            spawnedUidList.Add(spawnedUid);
            _containerSystem.Insert(spawnedUid, parentOrganContainer);

            // bruh
            if (_netManager.IsServer)
                _popupSystem.PopupEntity(KsPopupMessage.Create(PopupLocId, ("name", new KsPopupPrototypeName(datum.Entity))), bodyEntity.Owner, bodyEntity.Owner);

            if (maxCount is { } &&
                --maxCount == 0)
                return;
        }

        if (datum.Children is not { } children ||
            !bodyEntity.Comp.PresentOrganCategories.TryGetValue(datum.Category, out var childParentUid) ||
            _itemLimbQuery.HasComp(childParentUid) || // nothing grows on an item in place of a limb
            !_containerSystem.TryGetContainer(childParentUid, BodyHierarchySystem.ConstContainerId, out var childParentOrganContainer))
            return;

        foreach (var childDatum in children)
        {
            AddOrgan(bodyEntity, childParentOrganContainer, childDatum, spawnedUidList, categoryWhitelist, maxCount: ref maxCount);

            if (maxCount == 0)
                return;
        }
    }
}
