namespace Content.Shared._KS14.Localization;

/// <summary>
///     What the localisation resolver needs to know about one entity prototype: its place in the inheritance graph and
///         the three fields that decide its name and description.
/// </summary>
public sealed class KsPrototypeLocalizationData(
    string id, string[] parents, string? name, string? description, string? localizationId, bool isAbstract)
{
    public string Id { get; } = id;

    /// <summary>
    ///     Ids of the direct parents. <see cref="KsPrototypeLocalizationResolver.ResolveInheritedFields"/> removes any
    ///         that don't exist or would close a cycle, so afterwards every entry names a prototype in the graph.
    /// </summary>
    public string[] Parents { get; set; } = parents;

    /// <summary>The literal <c>name:</c>, inherited from the parents after resolving.</summary>
    public string? Name { get; set; } = name;

    /// <summary>The literal <c>description:</c>, inherited from the parents after resolving.</summary>
    public string? Description { get; set; } = description;

    /// <summary>The <c>localizationId:</c> that replaces <c>ent-{Id}</c> as the Fluent key, inherited after resolving.</summary>
    public string? LocalizationId { get; set; } = localizationId;

    /// <summary>Abstract prototypes can't be spawned, so they get no table entry of their own; they still lend fields to children.</summary>
    public bool Abstract { get; } = isAbstract;

    /// <summary>Set once inheritance has been applied to this prototype.</summary>
    public bool Resolved { get; set; }
}

public readonly record struct KsPrototypeTranslation(string Name, string Description);

/// <summary>
///     The one inheritance and fallback policy for prototype names and descriptions, shared by the build-time compiler
///         (<c>Content.Packaging</c>) and the runtime fallback (<c>ContentLocalizationManager</c>), so the packaged cache and
///         a hot-reloaded one can't disagree.
/// </summary>
/// <remarks>
///     <para>Call <see cref="ResolveInheritedFields"/> on a graph once, then <see cref="Resolve"/> per prototype.</para>
///     <para>
///         The order a translation is looked for in, for each of name and description, is: a Fluent entry in the
///             recipient's culture on the prototype itself, then on its parents (breadth first); a literal written on the
///             prototype or an ancestor that isn't merely inherited; and last the English entry, then the inherited literal.
///             An explicitly empty Fluent description is a valid override, not a miss.
///     </para>
/// </remarks>
public static class KsPrototypeLocalizationResolver
{
    /// <summary>
    ///     Applies inheritance to the whole graph (a child takes the name, description and localisation id its parents
    ///         have, first parent first), and repairs what can't be inherited from.
    /// </summary>
    /// <remarks>
    ///     A parent that isn't in <paramref name="prototypes"/>, and a parent that would make a prototype its own ancestor,
    ///         are dropped from <see cref="KsPrototypeLocalizationData.Parents"/> and reported to
    ///         <paramref name="diagnostics"/>; they do not throw. Everything else in the graph is still resolved.
    /// </remarks>
    public static void ResolveInheritedFields(
        IReadOnlyDictionary<string, KsPrototypeLocalizationData> prototypes,
        KsLocalizationDiagnostics? diagnostics = null)
    {
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        foreach (var prototype in prototypes.Values)
        {
            ResolveInheritedFields(prototype, prototypes, visiting, diagnostics);
        }
    }

    private static void ResolveInheritedFields(
        KsPrototypeLocalizationData prototype,
        IReadOnlyDictionary<string, KsPrototypeLocalizationData> prototypes,
        HashSet<string> visiting,
        KsLocalizationDiagnostics? diagnostics)
    {
        if (prototype.Resolved)
            return;

        visiting.Add(prototype.Id);
        var keptParents = new List<string>(prototype.Parents.Length);
        foreach (var parentId in prototype.Parents)
        {
            if (!prototypes.TryGetValue(parentId, out var parent))
            {
                diagnostics?.Warn($"Entity {prototype.Id} has parent {parentId}, which does not exist.");
                continue;
            }

            if (visiting.Contains(parentId))
            {
                diagnostics?.Warn($"Entity {prototype.Id} has parent {parentId}, which makes it its own ancestor.");
                continue;
            }

            ResolveInheritedFields(parent, prototypes, visiting, diagnostics);
            prototype.Name ??= parent.Name;
            prototype.Description ??= parent.Description;
            prototype.LocalizationId ??= parent.LocalizationId;
            keptParents.Add(parentId);
        }

        if (keptParents.Count != prototype.Parents.Length)
            prototype.Parents = keptParents.ToArray();

        visiting.Remove(prototype.Id);
        prototype.Resolved = true;
    }

    /// <summary>
    ///     The name and description of <paramref name="prototype"/> for one culture.
    /// </summary>
    /// <param name="prototypes">The graph, already passed through <see cref="ResolveInheritedFields"/>.</param>
    /// <param name="defaultCulture">Whether the culture is the server's own (English), which has no literal-name fallback chain.</param>
    /// <param name="nativePattern">Formats a Fluent key in the culture asked for, or null when that culture has no such entry.</param>
    /// <param name="englishPattern">As <paramref name="nativePattern"/>, for English.</param>
    public static KsPrototypeTranslation Resolve(
        KsPrototypeLocalizationData prototype,
        IReadOnlyDictionary<string, KsPrototypeLocalizationData> prototypes,
        bool defaultCulture,
        Func<string, string?> nativePattern,
        Func<string, string?> englishPattern)
    {
        var name = defaultCulture
            ? englishPattern(Key(prototype, description: false)) ?? prototype.Name ?? ""
            : ResolveField(prototype, prototypes, description: false, nativePattern, englishPattern);
        var description = ResolveField(prototype, prototypes, description: true, nativePattern, englishPattern);
        return new KsPrototypeTranslation(name, description);
    }

    private static string ResolveField(
        KsPrototypeLocalizationData prototype,
        IReadOnlyDictionary<string, KsPrototypeLocalizationData> prototypes,
        bool description,
        Func<string, string?> nativePattern,
        Func<string, string?> englishPattern)
    {
        var queue = new Queue<KsPrototypeLocalizationData>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        queue.Enqueue(prototype);
        while (queue.TryDequeue(out var ancestor))
        {
            if (!visited.Add(ancestor.Id))
                continue;

            if (nativePattern(Key(ancestor, description)) is { } value)
                return value; // An explicitly empty description is a valid override.

            // A literal counts as the ancestor's own only if it isn't just what a parent already had.
            var literal = Literal(ancestor, description);
            if (!ancestor.Abstract && literal != null && !IsInherited(ancestor, literal, prototypes, description))
                return literal;

            foreach (var parentId in ancestor.Parents)
            {
                if (prototypes.TryGetValue(parentId, out var parent))
                    queue.Enqueue(parent);
            }
        }

        return englishPattern(Key(prototype, description)) ?? Literal(prototype, description) ?? "";
    }

    private static bool IsInherited(
        KsPrototypeLocalizationData ancestor,
        string literal,
        IReadOnlyDictionary<string, KsPrototypeLocalizationData> prototypes,
        bool description)
    {
        foreach (var parentId in ancestor.Parents)
        {
            if (prototypes.TryGetValue(parentId, out var parent) && literal == Literal(parent, description))
                return true;
        }

        return false;
    }

    private static string? Literal(KsPrototypeLocalizationData prototype, bool description)
    {
        return description ? prototype.Description : prototype.Name;
    }

    /// <summary>The Fluent key a prototype's name (or description, as an attribute) is looked up under.</summary>
    public static string Key(KsPrototypeLocalizationData prototype, bool description)
    {
        return (prototype.LocalizationId ?? $"ent-{prototype.Id}") + (description ? ".desc" : "");
    }
}
