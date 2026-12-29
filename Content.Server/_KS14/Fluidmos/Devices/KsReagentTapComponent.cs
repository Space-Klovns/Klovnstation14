using Content.Shared.Atmos;

namespace Content.Server._KS14.Fluidmos.Devices;

/// <summary>
///     Lets reagents be drawn off into a held container from the air a device holds inside, and tells how many units there
///         are to draw when it is examined. The device's own system answers <see cref="KsGetTappedMixtureEvent"/> with that air.
/// </summary>
/// <seealso cref="KsReagentTapSystem"/>
[RegisterComponent, Access(typeof(KsReagentTapSystem))]
public sealed partial class KsReagentTapComponent : Component
{
    /// <summary>
    ///     Whether it draws liquid.
    /// </summary>
    [DataField]
    public bool Liquid = true;

    /// <summary>
    ///     Whether it condenses vapor, and gases that are the vapor of a reagent.
    /// </summary>
    [DataField]
    public bool Vapor = true;
}

/// <summary>
///     Asks an entity with a <see cref="KsReagentTapComponent"/> for the mixture to draw from.
/// </summary>
[ByRefEvent]
public record struct KsGetTappedMixtureEvent(GasMixture? Mixture);
