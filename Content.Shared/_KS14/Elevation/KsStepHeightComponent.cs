using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Elevation;

/// <summary>
///     Walks over surfaces up to <see cref="Height"/> high as if they weren't there, and is drawn on top of them, without
///         climbing. Surfaces that are <see cref="KsElevationSurfaceComponent.Solid"/> still stop it.
/// </summary>
/// <remarks>
///     Drawn on top only if it is tracked at all, which items and anything with a <c>Climbing</c> component are.
///         Networked, as collisions are predicted from it: added or changed on the server alone, the client would walk
///         into what the server lets it through.
/// </remarks>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(KsSharedElevationSystem))]
public sealed partial class KsStepHeightComponent : Component
{
    /// <summary>
    ///     The highest surface it steps onto, in pixels, 32 to a tile, as <see cref="KsElevationSurfaceComponent.Height"/>.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float Height;
}
