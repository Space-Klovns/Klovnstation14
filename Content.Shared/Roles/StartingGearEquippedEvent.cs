namespace Content.Shared.Roles;

/// <summary>
/// Raised directed on an entity when a new starting gear prototype has been equipped.
/// </summary>
[ByRefEvent]
public record struct StartingGearEquippedEvent(EntityUid Entity, Content.Shared._KS14.Station.KsGearPlacement? KsPlacement = null /* KS14: added, collects what handlers could not place */)
{
    public readonly EntityUid Entity = Entity;
}
