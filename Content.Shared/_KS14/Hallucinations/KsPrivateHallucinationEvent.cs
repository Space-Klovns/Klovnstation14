using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Hallucinations;

/// <summary>
///     Tells one client, and nobody else, to perceive something.
/// </summary>
/// <param name="id">What to perceive. The client reads the rest from the prototype.</param>
/// <param name="line">The line to show, for speech.</param>
/// <param name="speaker">The player the line is credited to, for speech from a real player.</param>
[Serializable, NetSerializable]
public sealed class KsPrivateHallucinationEvent(
    ProtoId<KsHallucinationPrototype> id,
    LocId? line = null,
    NetEntity? speaker = null) : EntityEventArgs
{
    public readonly ProtoId<KsHallucinationPrototype> Id = id;
    public readonly LocId? Line = line;
    public readonly NetEntity? Speaker = speaker;
}
