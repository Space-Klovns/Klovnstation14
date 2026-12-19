using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Minigames.Deathmatch;

/// <summary>
///     On the map of a deathmatch arena for as long as it exists, so a client can tell it is in one (ambient music).
///         An arena is only loaded when the match starts, so a lobby never has it.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsDeathmatchArenaMapComponent : Component;
