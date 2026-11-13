namespace Content.Server._KS14.Procedural;

/// <summary>The original native search cannot pay for another complete captured-allocation cleanup pass.</summary>
internal sealed class KsProcgenCleanupBudgetException() : Exception("Captured allocation cleanup work is exhausted.")
{
    internal const string IssueCode = "StageCleanupWorkBudget";
}
