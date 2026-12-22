using Content.Shared.Actions;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Flood.Forms;

/// <summary>
/// Produces a new form beside the performer, or beside its view, while the hive has room.
/// </summary>
public sealed partial class KsFloodSpawnActionEvent : InstantActionEvent
{
    /// <summary>
    /// What to spawn.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId Prototype;

    /// <summary>
    /// The forms that can produce this.
    /// </summary>
    [DataField(required: true)]
    public HashSet<KsFloodFormKind> Forms = new();

    /// <summary>
    /// Whether the new form counts against the infector cap rather than the cap on other forms.
    /// </summary>
    [DataField]
    public bool Infector;
}
