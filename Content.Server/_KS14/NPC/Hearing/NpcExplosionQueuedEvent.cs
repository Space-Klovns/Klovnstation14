using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.Hearing;

/// <summary>
///     Raised, broadcast, by <c>ExplosionSystem</c> when an explosion is queued, so that those who care to (NPCs, which hear
///         it: <c>NpcSensorSystem</c>) do not have to be known to it.
/// </summary>
/// <param name="Epicenter">Where it goes off.</param>
/// <param name="TotalIntensity">What it was queued with, before it is combined with another.</param>
/// <param name="Cause">What set it off, if anything.</param>
[ByRefEvent]
public readonly record struct NpcExplosionQueuedEvent(MapCoordinates Epicenter, float TotalIntensity, EntityUid? Cause);
