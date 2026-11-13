namespace Content.Server._KS14.Procedural;

internal enum KsProcgenNativeAttemptPhase : byte { Generation, Initialization, Connectivity, Accepted, Aborted }

/// <summary>Detached attempt evidence, never reusable scene geometry or permission to publish.</summary>
internal sealed record KsProcgenNativeSearchAttempt(int Ordinal, KsProcgenNativeAttemptPhase Phase,
    string? IssueCode, bool RetirementVerified, bool CoverRejected)
{
    internal int? ProceduralCandidateOrdinal { get; init; }
    internal int CoverOrdinal { get; init; } = -1;
    internal IReadOnlyList<int> ResidualOrdinals { get; init; } = [];
}

