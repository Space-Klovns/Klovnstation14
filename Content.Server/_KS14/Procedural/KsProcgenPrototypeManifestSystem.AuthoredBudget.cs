using System.Threading;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenPrototypeManifestSystem
{
    /// <summary>One explicit invocation ledger with separate authored and native-context allowances.</summary>
    private sealed class AuthoredReplayBudget(KsProcgenPrototypeManifestLimits limits, CancellationToken cancellationToken)
    {
        public ReplayAllowance Authored { get; } = new(
            limits.MaximumSourceReplayWork ?? limits.MaximumNodes * 16L,
            limits.MaximumSourceReplayCharacters ?? limits.MaximumCharacters * 16L,
            limits.MaximumSourceReplayBytes ?? limits.MaximumOwnedSourceBytes * 64L,
            "AuthoredReplayWorkBudget", "AuthoredReplayCharacterBudget", "AuthoredReplayByteBudget", cancellationToken);
        public ReplayAllowance Context { get; } = new(
            limits.MaximumReplayContextWork ?? limits.MaximumNodes * 128L,
            limits.MaximumReplayContextCharacters ?? limits.MaximumCharacters * 64L,
            limits.MaximumReplayContextBytes ?? (limits.Resources?.MaximumTotalBytes ?? 0) * 64L,
            "ReplayContextWorkBudget", "ReplayContextCharacterBudget", "ReplayContextByteBudget", cancellationToken);
    }

    private sealed class ReplayAllowance(long maximumWork, long maximumCharacters, long maximumBytes,
        string workIssue, string characterIssue, string byteIssue, CancellationToken cancellationToken)
    {
        private long _work;
        private long _characters;
        private long _bytes;
        public long RemainingBytes => maximumBytes - _bytes;

        public void Bytes(int amount)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (amount < 0 || amount > maximumBytes - _bytes)
                throw new KsProcgenCapturedPrototypeException(byteIssue);
            _bytes += amount;
        }


        public void Spend(int amount)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (amount < 0 || amount > maximumWork - _work)
                throw new KsProcgenCapturedPrototypeException(workIssue);
            _work += amount;
        }

        public void Characters(int amount)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (amount < 0 || amount > maximumCharacters - _characters)
                throw new KsProcgenCapturedPrototypeException(characterIssue);
            _characters += amount;
        }
    }
}
