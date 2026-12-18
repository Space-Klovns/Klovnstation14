namespace Content.Shared._KS14.Minigames.Modifiers;

/// <summary>
///     A modifier effect component that keeps acting on its own while a match runs (teleports, falling pods, a trail of
///         forcefields). Removed from the arena and every body when the match ends, so the winner's celebration is not
///         shelled or teleported away.
/// </summary>
public interface IKsMinigameModifierHazard;
