using Content.Shared._KS14.Extraction.Purge;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Purge;

/// <summary>
///     On the extraction rule: its raids lead up to their purge as this sequence says (a clock on each raid map, the
///         stages announced to the people on it). A rule without it purges without ceremony.
/// </summary>
[RegisterComponent]
public sealed partial class KsRaidPurgePresentationComponent : Component
{
    [DataField(required: true)]
    public ProtoId<KsRaidPurgeSequencePrototype> Sequence;
}
