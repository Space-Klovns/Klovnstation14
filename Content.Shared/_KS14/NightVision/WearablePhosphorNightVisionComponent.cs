using Robust.Shared.GameStates;

namespace Content.Shared._KS14.NightVision;

/// <summary>
///     Night vision worn as clothing: its wearer is given a <see cref="PhosphorNightVisionRecipientComponent"/> while
///         wearing it. Goes with a <see cref="PhosphorNightVisionComponent"/> that relays its overlay.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class WearablePhosphorNightVisionComponent : Component;
