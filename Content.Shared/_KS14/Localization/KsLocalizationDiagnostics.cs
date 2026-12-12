namespace Content.Shared._KS14.Localization;

/// <summary>
///     Collects the problems found while compiling prototype names, so that bad content is reported to the person who
///         wrote it rather than aborting the compile, and with it the build.
/// </summary>
/// <remarks>
///     <para>
///         A problem here is something the prototype manager and the YAML linter reject too (a parent that doesn't exist,
///             a duplicate id, an inheritance cycle). The name cache is an optimisation, not the place such content is
///             refused, so the compiler carries on with the best reading of what it was given.
///     </para>
///     <para>
///         Identical messages are kept once. Safe to share between threads.
///     </para>
/// </remarks>
public sealed class KsLocalizationDiagnostics
{
    private readonly List<string> _warnings = new();
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);

    /// <summary>The distinct warnings, in the order they were first reported.</summary>
    public IReadOnlyList<string> Warnings
    {
        get
        {
            lock (_warnings)
                return _warnings.ToArray();
        }
    }

    public int Count
    {
        get
        {
            lock (_warnings)
                return _warnings.Count;
        }
    }

    public void Warn(string message)
    {
        lock (_warnings)
        {
            if (_seen.Add(message))
                _warnings.Add(message);
        }
    }
}
