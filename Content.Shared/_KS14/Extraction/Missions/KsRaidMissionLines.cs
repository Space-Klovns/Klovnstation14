using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Missions;

/// <summary>
///     One posted mission as a player reads it, in the language of whoever asked: what to do, what it pays, the
///         prototype whose sprite goes with it, and who took it if someone did (<see cref="TakenBy"/> is empty while <see cref="Claimed"/> is false). Built by
///         <see cref="KsSharedRaidMissionSystem.Describe"/> for both the board's window and its examine text.
/// </summary>
public readonly record struct KsRaidMissionLines(string Objective, string Reward, EntProtoId? Subject, string TakenBy, bool Claimed, Color? RewardColor = null);
