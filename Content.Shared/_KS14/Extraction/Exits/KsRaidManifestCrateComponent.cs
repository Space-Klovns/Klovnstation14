using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Extraction.Exits;

/// <summary>
///     A heavy manifest crate: the cargo a crate pad wants in its cradle before it sends anyone out. Only what lay in the
///         facility when the raid opened counts, by its loot stamp, so a crate brought in does not; and only once: a
///         crate brought out is marked delivered, and no pad takes it again. It still sells.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class KsRaidManifestCrateComponent : Component
{
    /// <summary>
    ///     Whether the crate was brought out by a pad already. Networked, so the client predicts the pad's refusal.
    /// </summary>
    [DataField, AutoNetworkedField, Access(typeof(KsSharedExtractionCratePadSystem)), ViewVariables(VVAccess.ReadOnly)]
    public bool Delivered;

    /// <summary>
    ///     What the crate's delivery tells whoever brought it out, at the return point; takes <c>$score</c>, what it scored
    ///         them.
    /// </summary>
    [DataField]
    public LocId DeliveredMessage = "ks-extraction-crate-pad-delivered";

    [DataField]
    public SoundSpecifier? DeliveredSound;
}
