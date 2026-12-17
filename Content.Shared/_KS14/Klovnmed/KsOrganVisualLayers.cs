using Content.Shared.Body;

namespace Content.Shared._KS14.Klovnmed;

/// <summary>
///     Body sprite layers for <see cref="VisualOrganComponent.Layer"/> beyond the humanoid ones: over the clothing, one
///         for each limb, for a limb that isn't flesh, as a chainsaw for an arm, which no sleeve covers. One each so two
///         such limbs don't draw over each other.
/// </summary>
public enum KsOrganVisualLayers : byte
{
    OverClothingArmLeft,
    OverClothingArmRight,
    OverClothingHandLeft,
    OverClothingHandRight,
    OverClothingLegLeft,
    OverClothingLegRight,
    OverClothingFootLeft,
    OverClothingFootRight,
}
