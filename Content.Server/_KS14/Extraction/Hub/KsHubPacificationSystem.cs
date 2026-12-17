using Content.Server._KS14.Extraction.Rule;
using Content.Shared.CombatMode.Pacification;
using Content.Shared.Mobs.Components;

namespace Content.Server._KS14.Extraction.Hub;

/// <summary>
///     Every mob on the map of an extraction hub (<see cref="KsExtractionHubMapComponent"/>) is pacified while it is
///         there: those spawned or placed in it, and those coming back from a raid. Acts on the move, not on a timer.
/// </summary>
public sealed partial class KsHubPacificationSystem : EntitySystem
{
    [Dependency] private EntityQuery<KsExtractionHubMapComponent> _hubQuery = default!;

    [SubscribeLocalEvent]
    private void OnMobParentChanged(Entity<MobStateComponent> entity, ref EntParentChangedMessage args)
    {
        Refresh(entity.Owner, args.Transform.MapUid);
    }

    [SubscribeLocalEvent]
    private void OnMobStartup(Entity<MobStateComponent> entity, ref ComponentStartup args)
    {
        Refresh(entity.Owner, Transform(entity.Owner).MapUid);
    }

    /// <summary>
    ///     Mobs already standing on a hub's map when it is marked (a hub is loaded whole, then marked).
    /// </summary>
    [SubscribeLocalEvent]
    private void OnHubStartup(Entity<KsExtractionHubMapComponent> entity, ref ComponentStartup args)
    {
        var query = EntityQueryEnumerator<MobStateComponent, TransformComponent>();
        while (query.MoveNext(out var mobUid, out _, out var transformComponent))
        {
            if (transformComponent.MapUid == entity.Owner)
                Refresh(mobUid, entity.Owner);
        }
    }

    private void Refresh(EntityUid mobUid, EntityUid? mapUid)
    {
        var inHub = mapUid is { } map && _hubQuery.HasComp(map);
        var ours = HasComp<KsHubPacifiedComponent>(mobUid);

        if (inHub && !ours && !HasComp<PacifiedComponent>(mobUid))
        {
            AddComp<PacifiedComponent>(mobUid);
            AddComp<KsHubPacifiedComponent>(mobUid);
        }
        else if (!inHub && ours)
        {
            RemComp<PacifiedComponent>(mobUid);
            RemComp<KsHubPacifiedComponent>(mobUid);
        }
    }
}
