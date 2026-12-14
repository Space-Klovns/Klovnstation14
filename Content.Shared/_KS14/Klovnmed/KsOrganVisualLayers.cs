using Content.Shared.Body;

namespace Content.Shared._KS14.Klovnmed;

/// <summary>
///     Body sprite layers for <see cref="VisualOrganComponent.Layer"/> beyond the humanoid ones.
/// </summary>
public enum KsOrganVisualLayers : byte
{
    /// <summary>
    ///     Over the clothing: a limb that isn't flesh, as a chainsaw for an arm, which no sleeve covers.
    /// </summary>
    OverClothing,
}
