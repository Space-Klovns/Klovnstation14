namespace Content.Server._KS14.Extraction.Power;

/// <summary>
///     The raid district a repair crew member was sent to put right (<see cref="KsRaidRepairDispatchSystem"/>). Added the
///         first time it is sent; both fields are null between jobs.
/// </summary>
[RegisterComponent, Access(typeof(KsRaidRepairDispatchSystem))]
public sealed partial class KsRaidRepairJobComponent : Component
{
    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid? RaidMap;

    [ViewVariables(VVAccess.ReadOnly)]
    public int? District;
}
