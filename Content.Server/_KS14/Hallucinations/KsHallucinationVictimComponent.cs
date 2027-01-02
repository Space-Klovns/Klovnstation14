using Content.Shared._KS14.Hallucinations;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server._KS14.Hallucinations;

/// <summary>
///     A body in a hallucination zone. Not networked: a client is only ever told about single events.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(KsHallucinationVictimSystem), typeof(KsHallucinationDirectorSystem))]
public sealed partial class KsHallucinationVictimComponent : Component
{
    [DataField]
    public ProtoId<KsHallucinationProfilePrototype> Profile;

    /// <summary>
    ///     When this body entered the zone.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan EnteredAt;

    /// <summary>
    ///     When the next event is due. Null until the first interval has been rolled.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan? NextEvent;
}
