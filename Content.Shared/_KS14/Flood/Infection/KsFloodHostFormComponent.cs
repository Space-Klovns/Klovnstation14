using Content.Shared._KS14.Flood.Forms;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Flood.Infection;

/// <summary>
/// A body that turns into a form of its own, whatever its species.
/// </summary>
[RegisterComponent]
public sealed partial class KsFloodHostFormComponent : Component
{
    /// <summary>
    /// The form it turns into.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId Form;

    /// <summary>
    /// How that form looks, if not as it does by default.
    /// </summary>
    [DataField]
    public KsFloodLook? Look;
}
