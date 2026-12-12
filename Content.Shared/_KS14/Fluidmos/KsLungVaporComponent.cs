using Content.Shared.Body.Systems;

namespace Content.Shared._KS14.Fluidmos;

/// <summary>
///     Unlinked vapor a lung has breathed in that doesn't yet make a whole 0.01u of reagent. It waits here for the next
///         breath instead of being rounded away or handed back to the tank, so a dilute tank still delivers in the end.
///         Lost if the lung is deleted. Server only: not networked.
/// </summary>
[RegisterComponent, Access(typeof(LungSystem), Other = AccessPermissions.ReadExecute)]
public sealed partial class KsLungVaporComponent : Component
{
    [DataField]
    public KsFluidMixture Pending = new();
}
