using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Weapons.AimedApart;

/// <summary>
/// For something small that rides on mobs. While it is parented to one, a shot aimed at it passes through its mount, and
/// any other shot passes through it for as long as the mount stands.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsAimedApartFromMountComponent : Component;
