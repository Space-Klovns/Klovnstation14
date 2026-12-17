using Content.Server._KS14.Extraction.Events;

namespace Content.Server._KS14.Extraction.Response;

/// <summary>
///     What the override is doing now (<see cref="KsRaidOverrideSystem.GetStatus"/>). Times are from now.
/// </summary>
public readonly record struct KsRaidOverrideStatus(
    KsRaidOverrideStage Stage,
    TimeSpan? WindUpLeft,
    int Crew,
    TimeSpan? OriginalRemaining,
    TimeSpan? Remaining,
    bool HasConsole);
