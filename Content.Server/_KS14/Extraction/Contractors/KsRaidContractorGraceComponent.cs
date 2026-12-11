namespace Content.Server._KS14.Extraction.Contractors;

/// <summary>
///     On a contractor whose player let go of its living body on a raid map (a disconnect, or deliberately ghosting):
///         <see cref="KsRaidContractorSystem.IsPresent"/> keeps counting it until <see cref="GraceEnd"/>. Added when the
///         player detaches, removed when one attaches again.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause, Access(typeof(KsRaidContractorSystem), Other = AccessPermissions.Read)]
public sealed partial class KsRaidContractorGraceComponent : Component
{
    /// <summary>
    ///     When the contractor stops counting, in game time.
    /// </summary>
    [DataField, AutoPausedField]
    public TimeSpan GraceEnd;
}
