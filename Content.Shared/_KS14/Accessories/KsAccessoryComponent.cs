using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Accessories;

/// <summary>
///     On an item that can be attached to a <see cref="KsAccessoryHolderComponent"/>.
/// </summary>
[RegisterComponent, Access(typeof(KsSharedAccessorySystem))]
public sealed partial class KsAccessoryComponent : Component
{
    [DataField(required: true)]
    public ProtoId<KsAccessoryCategoryPrototype> Category;

    /// <summary>
    ///     Explicit worn layers; species-keyed variants as "Species" keys, the default as "".
    /// </summary>
    [DataField]
    public Dictionary<string, List<PrototypeLayerData>> WornVisuals = new();

    /// <summary>
    ///     Without <see cref="WornVisuals"/>: state "prefix-accessory" (or "accessory") in the item's own RSI.
    /// </summary>
    [DataField]
    public string? WornPrefix;

    [DataField]
    public TimeSpan StripDelay = TimeSpan.FromSeconds(2);

    [DataField]
    public SoundSpecifier? AttachSound;

    [DataField]
    public SoundSpecifier? DetachSound;
}
