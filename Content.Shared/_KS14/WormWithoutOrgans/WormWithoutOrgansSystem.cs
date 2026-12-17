using Content.Shared._KS14.Klovnmed;
using Content.Shared._KS14.Klovnmed.OrganStandsInFor;
using Content.Shared.Body;
using Content.Shared.Movement.Components;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.WormWithoutOrgans;

public sealed partial class WormWithoutOrgansSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;

    [Dependency] private BodyHierarchySystem _bodyHierarchySystem = default!;

    [Dependency] private EntityQuery<KsOrganStandsInForComponent> _standsInForQuery = default!;

    private bool HasAllRequiredOrgans(Entity<WormWithoutOrgansComponent> entity, BodyComponent bodyComponent)
    {
        foreach (var requiredCategory in entity.Comp.Categories)
        {
            if (_bodyHierarchySystem.HasOrganOrStandIn((entity, bodyComponent), requiredCategory))
                continue;

            return false;
        }

        return true;
    }

    /// <summary>
    ///     Whether gaining or losing this organ can change <see cref="HasAllRequiredOrgans"/>.
    /// </summary>
    private bool IsRequiredOrgan(Entity<WormWithoutOrgansComponent> entity, Entity<OrganComponent> organ)
    {
        if (organ.Comp.Category is { } category && entity.Comp.Categories.Contains(category))
            return true;

        if (!_standsInForQuery.TryComp(organ, out var standsInForComponent))
            return false;

        foreach (var standsInForCategory in standsInForComponent.Categories)
        {
            if (entity.Comp.Categories.Contains(standsInForCategory))
                return true;
        }

        return false;
    }

    [SubscribeLocalEvent]
    private void OnOrganInserted(Entity<WormWithoutOrgansComponent> entity, ref OrganInsertedIntoEvent args)
    {
        if (_gameTiming.ApplyingState)
            return;

        if (!IsRequiredOrgan(entity, (args.Organ, args.OrganComponent)) ||
            !HasComp<WormComponent>(entity) ||
            !HasAllRequiredOrgans(entity, args.BodyComponent))
            return;

        RemComp<WormComponent>(entity);
    }

    [SubscribeLocalEvent]
    private void OnOrganRemoved(Entity<WormWithoutOrgansComponent> entity, ref OrganRemovedFromEvent args)
    {
        if (_gameTiming.ApplyingState)
            return;

        if (!IsRequiredOrgan(entity, (args.Organ, args.OrganComponent)) ||
            HasComp<WormComponent>(entity) ||
            HasAllRequiredOrgans(entity, args.BodyComponent))
            return;

        AddComp<WormComponent>(entity);
    }
}
