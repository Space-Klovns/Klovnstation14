using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenPreviewOperationSystem
{
    /// <summary>Common synchronous read boundary; event observation is not arbitrary side-effect isolation.</summary>
    internal bool ObserveRead<T>(Func<(bool Success, T? Value, KsProcgenIssue? Issue)> read,
        out T? value, out KsProcgenIssue? issue, string operation) where T : class
    {
        value = null;
        if (!TryEnterRead(out var lease, out issue)) return false;
        using var readScope = lease!;
        var observation = readScope.Observation;
        (bool Success, T? Value, KsProcgenIssue? Issue) result;
        try { result = read(); }
        catch
        {
            if (!CheckObservedRead(observation, out var mutation)) Log.Error($"{operation}: {mutation!.Code}: {mutation.Message}");
            throw;
        }
        if (!CheckObservedRead(observation, out var observed))
        {
            Log.Error($"{operation}: {observed!.Code}: {observed.Message} Read result: {result.Issue?.Code ?? (result.Success ? "Success" : "Failed")}.");
            issue = result.Issue ?? observed;
            return false;
        }
        value = result.Success ? result.Value : null; issue = result.Issue; return result.Success;
    }
}
