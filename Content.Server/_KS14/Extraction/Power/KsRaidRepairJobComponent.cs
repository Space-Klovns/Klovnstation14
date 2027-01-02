namespace Content.Server._KS14.Extraction.Power;

/// <summary>
///     The job a repair crew member was sent on (<see cref="KsRaidRepairDispatchSystem"/>): a raid map's generator, or one
///         of its districts. Added the first time it is sent.
/// </summary>
[RegisterComponent, Access(typeof(KsRaidRepairDispatchSystem))]
public sealed partial class KsRaidRepairJobComponent : Component
{
    /// <summary>
    ///     Null between jobs.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid? RaidMap;

    /// <summary>
    ///     With <see cref="RaidMap"/> set, the district to put right; null is the generator's job.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public int? District;
}
