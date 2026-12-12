using Robust.Shared.Audio;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Exits;

/// <summary>
///     Makes an extraction point a crate pad: it sends no one out until a stamped manifest crate sits in its cradle, an
///         item slot of the pad's (<c>ItemSlots</c>, whitelisted to <see cref="KsRaidManifestCrateComponent"/>). The crate
///         rides out with whoever the pad sends, lands beside them at the return point, and is scored to them. The slot
///         and the stamp are networked, so the client predicts the refusal. Only settings.
/// </summary>
[RegisterComponent]
public sealed partial class KsExtractionCratePadComponent : Component
{
    /// <summary>
    ///     The pad's item slot for the crate.
    /// </summary>
    [DataField]
    public string SlotId = "cradle";

    /// <summary>
    ///     What the pad says to someone who uses it with an empty cradle, and what examine shows it waiting for.
    /// </summary>
    [DataField]
    public LocId EmptyMessage = "ks-extraction-crate-pad-empty";

    /// <summary>
    ///     What the pad says when the crate in its cradle was not in the facility when the raid opened.
    /// </summary>
    [DataField]
    public LocId UnstampedMessage = "ks-extraction-crate-pad-unstamped";

    [DataField]
    public SoundSpecifier? RefuseSound;

    /// <summary>
    ///     What the pad tells whoever its crate came out with, at the return point; takes <c>$score</c>, what the crate
    ///         scored them.
    /// </summary>
    [DataField]
    public LocId DeliveredMessage = "ks-extraction-crate-pad-delivered";

    [DataField]
    public SoundSpecifier? DeliveredSound;
}

[Serializable, NetSerializable]
public enum KsExtractionCratePadVisuals : byte
{
    /// <summary>
    ///     Whether the cradle holds a crate.
    /// </summary>
    Loaded,
}
