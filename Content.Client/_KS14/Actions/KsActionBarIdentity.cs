namespace Content.Client._KS14.Actions;

/// <summary>
///     Matching rules for persisted action identities.
/// </summary>
public static class KsActionBarIdentity
{
    /// <summary>
    ///     Whether a saved identity refers to the same action as a live one.
    /// </summary>
    public static bool MatchesSaved(KsSavedActionIdentity saved, KsSavedActionIdentity current)
    {
        return saved.ActionPrototype == current.ActionPrototype &&
               saved.Occurrence == current.Occurrence &&
               NormalizeProvider(saved.ProviderPrototype) == NormalizeProvider(current.ProviderPrototype);
    }

    /// <summary>
    ///     Collapses an absent provider to null, so that a missing, empty and whitespace provider all
    ///         compare equal.
    /// </summary>
    public static string? NormalizeProvider(string? providerPrototype)
    {
        return string.IsNullOrWhiteSpace(providerPrototype) ? null : providerPrototype;
    }

    /// <summary>
    ///     The identity as a value that can be compared and hashed.
    /// </summary>
    public static KsActionBarKey ToKey(KsSavedActionIdentity identity)
    {
        return new KsActionBarKey(
            identity.ActionPrototype,
            NormalizeProvider(identity.ProviderPrototype),
            identity.Occurrence);
    }
}

/// <summary>
///     Identity of one action across sessions.
/// </summary>
/// <param name="ActionPrototype">Prototype of the action entity itself.</param>
/// <param name="ProviderPrototype">Prototype of the item granting it, or null if innate.</param>
/// <param name="Occurrence">
///     Which of several otherwise identical actions this is, counted in a stable sort order.
/// </param>
public readonly record struct KsActionBarKey(
    string ActionPrototype,
    string? ProviderPrototype,
    int Occurrence);
