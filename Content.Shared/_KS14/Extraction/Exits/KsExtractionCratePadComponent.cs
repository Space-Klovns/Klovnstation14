using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Exits;

/// <summary>
///     Makes an extraction point a crate pad: it sends no one out until a stamped manifest crate sits in its cradle, an
///         item slot of the pad's (<c>ItemSlots</c>, whitelisted to <see cref="KsRaidManifestCrateComponent"/>). The crate
///         rides out with whoever the pad sends, lands beside them at the return point, and is scored to them
///         (<see cref="KsRaidManifestCrateComponent"/>). The slot
///         and the stamp are networked, so the client predicts the refusal. Settings, and the raid the pad serves.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class KsExtractionCratePadComponent : Component
{
    /// <summary>
    ///     The stamp of the raid this pad serves (unique for the server's lifetime), set when that raid opens (when its
    ///         loot is stamped), or when the pad is placed on it while it is open: a crate stamped in any other raid is
    ///         turned away. Null (a pad that saw no raid open): any stamped crate does.
    /// </summary>
    [DataField, AutoNetworkedField, Access(typeof(KsSharedExtractionCratePadSystem))]
    public int? RaidStamp;

    /// <summary>
    ///     What generation lays in the facility for this pad: <see cref="CargoCount"/> of these, on free room tiles at
    ///         least <see cref="MinCargoDistance"/> steps by foot from it. Null: nothing, the crate must be found
    ///         elsewhere.
    /// </summary>
    [DataField]
    public EntProtoId<KsRaidManifestCrateComponent>? Cargo;

    [DataField]
    public int CargoCount = 1;

    /// <summary>
    ///     Steps by foot from the pad that a crate laid for it is at least; closer tiles are used only when none that
    ///         far is free.
    /// </summary>
    [DataField]
    public int MinCargoDistance = 40;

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

    /// <summary>
    ///     What the pad says when the crate in its cradle was stamped in an earlier raid than the one it serves.
    /// </summary>
    [DataField]
    public LocId StaleMessage = "ks-extraction-crate-pad-stale";

    /// <summary>
    ///     What the pad says when the crate in its cradle was delivered already: brought out once, it opens no pad again.
    /// </summary>
    [DataField]
    public LocId SpentMessage = "ks-extraction-crate-pad-spent";

    [DataField]
    public SoundSpecifier? RefuseSound;

    /// <summary>
    ///     Spawned on the pad when the pod lifts off with its crate: the pad's beam.
    /// </summary>
    [DataField]
    public EntProtoId? LaunchEffect;
}

[Serializable, NetSerializable]
public enum KsExtractionCratePadVisuals : byte
{
    /// <summary>
    ///     Whether the cradle holds a crate.
    /// </summary>
    Loaded,
}
