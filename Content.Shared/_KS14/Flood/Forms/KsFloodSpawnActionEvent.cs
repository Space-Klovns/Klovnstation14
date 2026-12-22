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
}
