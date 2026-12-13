using Robust.Shared.Map;

namespace Content.Server._KS14.Extraction.Deployment;

/// <summary>
///     Raised, broadcast, once <see cref="KsRaidTravelSystem.TryTravel"/> has moved something between the hub and a raid
///         or inside one: for whatever listens to the moment (effects, sounds) without being called from every place
///         that sends a mob.
/// </summary>
[ByRefEvent]
public readonly record struct KsRaidTraveledEvent(EntityUid TravelerUid, EntityCoordinates Origin, EntityCoordinates Destination);
