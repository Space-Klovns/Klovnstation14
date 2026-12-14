using System.Numerics;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Accessories;

/// <summary>
///     On a jumpsuit: it can carry <see cref="KsAccessoryComponent"/> items, which live in its container.
///         Configuration only; the contents are the container's, which the engine networks.
/// </summary>
[RegisterComponent, Access(typeof(KsSharedAccessorySystem))]
public sealed partial class KsAccessoryHolderComponent : Component
{
    [DataField]
    public string ContainerId = "ks_accessories";

    /// <summary>
    ///     Category -> how many of that category fit. A category missing here is refused.
    /// </summary>
    [DataField]
    public Dictionary<ProtoId<KsAccessoryCategoryPrototype>, int> Slots = new() { ["Armband"] = 1 };

    /// <summary>
    ///     How many accessories fit in total, whatever their category.
    /// </summary>
    [DataField]
    public int MaxAccessories = 3;

    /// <summary>
    ///     Where the first accessory is drawn on the jumpsuit's own icon, in tiles from the icon's centre (up is
    ///         positive).
    /// </summary>
    [DataField]
    public Vector2 IconOffset = new(0.25f, -0.25f);

    /// <summary>
    ///     How much further each accessory already drawn on the icon moves the next one.
    /// </summary>
    [DataField]
    public Vector2 IconOffsetStep = new(0f, 0.0625f);
}
