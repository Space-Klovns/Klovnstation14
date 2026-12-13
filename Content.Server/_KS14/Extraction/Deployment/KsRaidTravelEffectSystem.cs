using Content.Shared._KS14.Extraction.Deployment;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Deployment;

/// <summary>
///     Puts the short-lived effects of <see cref="KsRaidTravelEffectsPrototype"/> at both ends of a trip. They are
///         entities in the world, so everyone nearby sees them; they change nothing about the traveller.
/// </summary>
public sealed partial class KsRaidTravelEffectSystem : EntitySystem
{
    [SubscribeLocalEvent]
    private void OnRaidTraveled(ref KsRaidTraveledEvent args)
    {
        foreach (var effects in ProtoMan.EnumeratePrototypes<KsRaidTravelEffectsPrototype>())
        {
            SpawnAll(effects.Departure, args.Origin);
            SpawnAll(effects.Arrival, args.Destination);
        }
    }

    private void SpawnAll(List<EntProtoId> effectIds, Robust.Shared.Map.EntityCoordinates coordinates)
    {
        if (!coordinates.IsValid(EntityManager))
            return;

        foreach (var effectId in effectIds)
        {
            Spawn(effectId, coordinates);
        }
    }
}
