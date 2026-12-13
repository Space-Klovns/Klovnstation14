using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared.Mobs.Components;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Deployment;

/// <summary>
///     Puts the short-lived effects of a <see cref="KsRaidTravelEffectsPrototype"/> at both ends of a mob's trip. They
///         are entities in the world, so everyone nearby sees them; they change nothing about the traveller.
/// </summary>
public sealed partial class KsRaidTravelEffectSystem : EntitySystem
{
    [Dependency] private EntityQuery<MobStateComponent> _mobStateQuery = default!;

    [SubscribeLocalEvent]
    private void OnRaidTraveled(ref KsRaidTraveledEvent args)
    {
        // A crate sent along with its mob would double the flash.
        if (!_mobStateQuery.HasComp(args.TravelerUid)
            || !ProtoMan.TryIndex(args.Effects, out var effects))
            return;

        SpawnAll(effects.Departure, args.Origin);
        SpawnAll(effects.Arrival, args.Destination);
    }

    private void SpawnAll(List<EntProtoId> effectIds, EntityCoordinates coordinates)
    {
        if (!coordinates.IsValid(EntityManager))
            return;

        foreach (var effectId in effectIds)
        {
            Spawn(effectId, coordinates);
        }
    }
}
