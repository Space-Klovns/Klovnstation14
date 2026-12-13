namespace Content.Shared._KS14.Accessories;

/// <summary>
///     Accessories spawned for a mob that has no jumpsuit yet. Role loadouts are applied before the job's own
///     gear, so they wait here until <see cref="Content.Shared.Roles.StartingGearEquippedEvent"/>.
///     Transient: it lives within one spawn and is not saved.
/// </summary>
[RegisterComponent, Access(typeof(KsSharedAccessorySystem))]
public sealed partial class KsPendingAccessoriesComponent : Component
{
    public List<EntityUid> Accessories = new();
}
