using Content.Shared._KS14.Localization;
using Content.Shared._KS14.Prototypes;
using Robust.Packaging.AssetProcessing;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Packaging._KS14.Localization;

/// <summary>
///     Reads the entity prototypes out of the YAML resource files into the inheritance graph the resolver works on,
///         mirroring how the prototype manager loads them: normal files, then replacements, then partials.
/// </summary>
/// <remarks>
///     It only looks at the five fields that decide a name (<c>id</c>, <c>parent</c>, <c>name</c>,
///         <c>description</c>, <c>localizationId</c>) and <c>abstract</c>. Content the prototype manager would reject is
///         reported to the diagnostics and skipped, never thrown: a file that doesn't parse costs its own prototypes and
///         nothing else.
/// </remarks>
internal sealed class KsPrototypeYamlReader
{
    private const string PartialOnlyTag = "!PartialOnly";
    private const string CreateVariantsTag = "!type:CreateVariants";

    private readonly KsLocalizationDiagnostics _diagnostics;
    private readonly Dictionary<string, KsPrototypeLocalizationData> _prototypes = new(StringComparer.Ordinal);
    private readonly List<PendingPartial> _partials = [];
    private readonly string[] _ignoredPaths;
    private readonly string[] _registeredPartialPaths;

    private KsPrototypeYamlReader(IReadOnlyCollection<AssetFile> files, KsLocalizationDiagnostics diagnostics)
    {
        _diagnostics = diagnostics;
        _ignoredPaths = ReadIgnoredPaths(files);
        _registeredPartialPaths = KsPartialPrototypes.ListedPaths
            .Select(path => path.ToString().TrimStart('/'))
            .ToArray();
    }

    /// <summary>
    ///     The entity prototypes among <paramref name="files"/> (already in a stable order) with partials applied. Parents
    ///         are not resolved or checked here; that is <see cref="KsPrototypeLocalizationResolver.ResolveInheritedFields"/>'s job.
    /// </summary>
    public static Dictionary<string, KsPrototypeLocalizationData> Read(
        IReadOnlyCollection<AssetFile> files, KsLocalizationDiagnostics diagnostics)
    {
        var reader = new KsPrototypeYamlReader(files, diagnostics);
        reader.ReadFiles(files);
        reader.ApplyPartials();
        return reader._prototypes;
    }

    private void ReadFiles(IReadOnlyCollection<AssetFile> files)
    {
        // Replacements overwrite what normal loading produced, so they go last. The sort is stable.
        var ordered = files
            .Where(file => KsPrototypeNameCacheSources.IsPrototypeFile(file.Path)
                           || KsPrototypeNameCacheSources.IsReplacement(file.Path))
            .OrderBy(file => KsPrototypeNameCacheSources.IsReplacement(file.Path));

        foreach (var file in ordered)
        {
            foreach (var mapping in ReadMappings(file))
            {
                ReadEntity(file.Path, mapping);
            }
        }
    }

    private void ReadEntity(string path, MappingDataNode mapping)
    {
        if (!mapping.TryGet("type", out ValueDataNode? typeNode) || typeNode.IsNull || typeNode.Value != "entity")
            return;

        var partialOnly = typeNode.Tag == PartialOnlyTag;
        if (partialOnly || IsInPartialLocation(path))
        {
            _partials.Add(new PendingPartial(mapping, partialOnly, path));
            return;
        }

        if (mapping.TryGet("id", out DataNode? idNode) && idNode is MappingDataNode idVariants && idVariants.Tag == CreateVariantsTag)
        {
            if (VariantValues(idVariants) is not { Length: > 0 } variantIds)
            {
                _diagnostics.Warn($"{path}: an entity has an invalid variant id.");
                return;
            }

            for (var index = 0; index < variantIds.Length; index++)
            {
                var variantId = variantIds[index];
                AddPrototype(path, variantId, CreateVariantPrototype(variantId, mapping, path, index));
            }

            return;
        }

        if (Scalar(mapping, "id") is not { } id)
        {
            _diagnostics.Warn($"{path}: an entity has no id.");
            return;
        }

        AddPrototype(path, id, CreatePrototype(id, mapping, path));
    }

    private void AddPrototype(string path, string id, KsPrototypeLocalizationData prototype)
    {
        if (KsPrototypeNameCacheSources.IsReplacement(path))
        {
            if (!_prototypes.TryGetValue(id, out var original) || original.Abstract)
                _diagnostics.Warn($"{path}: replacement entity {id} replaces nothing spawnable, so it is ignored.");
            else
                _prototypes[id] = prototype;

            return;
        }

        // The first definition wins. The prototype manager rejects a duplicate outright, so this only decides what
        // the name cache says in the meantime.
        if (!_prototypes.TryAdd(id, prototype))
            _diagnostics.Warn($"{path}: duplicate entity {id}; the first definition is kept.");
    }

    private KsPrototypeLocalizationData CreatePrototype(string id, MappingDataNode mapping, string path)
    {
        return new KsPrototypeLocalizationData(
            id,
            Parents(mapping) ?? [],
            Scalar(mapping, "name"),
            Scalar(mapping, "description"),
            Scalar(mapping, "localizationId"),
            isAbstract: IsAbstract(mapping) || IsIgnored(path));
    }

    private KsPrototypeLocalizationData CreateVariantPrototype(
        string id, MappingDataNode mapping, string path, int variantIndex)
    {
        return new KsPrototypeLocalizationData(
            id,
            VariantParents(mapping, variantIndex) ?? [],
            VariantScalar(mapping, "name", variantIndex),
            VariantScalar(mapping, "description", variantIndex),
            VariantScalar(mapping, "localizationId", variantIndex),
            isAbstract: IsAbstract(mapping) || IsIgnored(path));
    }

    /// <summary>
    ///     Partials apply after every other file, as the prototype manager does. They merge into the prototype they
    ///         name; the fields they state replace the original's, the rest are kept.
    /// </summary>
    private void ApplyPartials()
    {
        foreach (var partial in _partials)
        {
            if (Scalar(partial.Mapping, "id") is not { } id)
            {
                _diagnostics.Warn($"{partial.Path}: a partial entity has no id.");
                continue;
            }

            if (!_prototypes.TryGetValue(id, out var original))
            {
                // No original: a !PartialOnly does nothing, anything else is a prototype of its own.
                if (!partial.PartialOnly)
                    _prototypes.Add(id, new KsPrototypeLocalizationData(id, Parents(partial.Mapping) ?? [],
                        Scalar(partial.Mapping, "name"), Scalar(partial.Mapping, "description"),
                        Scalar(partial.Mapping, "localizationId"), IsAbstract(partial.Mapping)));

                continue;
            }

            MergePartial(original, partial.Mapping);
        }
    }

    private static void MergePartial(KsPrototypeLocalizationData original, MappingDataNode partial)
    {
        if (Scalar(partial, "name") is { } name)
            original.Name = name;

        if (Scalar(partial, "description") is { } description)
            original.Description = description;

        if (Scalar(partial, "localizationId") is { } localizationId)
            original.LocalizationId = localizationId;

        // As the prototype manager merges them: a list is added to, a single value replaces.
        if (Parents(partial) is { } parents)
        {
            original.Parents = partial.TryGet("parent", out var parentNode) && parentNode is SequenceDataNode
                ? original.Parents.Concat(parents).Distinct().ToArray()
                : parents;
        }
    }

    private bool IsInPartialLocation(string path)
    {
        return IsRegisteredPartialPath(path) || KsPrototypeNameCacheSources.IsPrototypeFile(path) && KsPartialPrototypes.IsPartialFile(path);
    }

    /// <summary>A registered path with an extension is one file; one without is a whole directory.</summary>
    private bool IsRegisteredPartialPath(string path)
    {
        foreach (var partialPath in _registeredPartialPaths)
        {
            if (path == partialPath)
                return true;

            if (Path.GetExtension(partialPath).Length == 0
                && path.StartsWith(partialPath.TrimEnd('/') + "/", StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private bool IsIgnored(string path)
    {
        foreach (var ignored in _ignoredPaths)
        {
            if (path == ignored || path.StartsWith(ignored.TrimEnd('/') + "/", StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private string[] ReadIgnoredPaths(IReadOnlyCollection<AssetFile> files)
    {
        var paths = new List<string>();
        foreach (var file in files.Where(file => KsPrototypeNameCacheSources.IsIgnoreList(file.Path)))
        {
            foreach (var document in ReadDocuments(file))
            {
                if (document.Root is SequenceDataNode sequence)
                    paths.AddRange(sequence.Sequence.OfType<ValueDataNode>().Select(node => node.Value.TrimStart('/')));
            }
        }

        return paths.ToArray();
    }

    private IEnumerable<MappingDataNode> ReadMappings(AssetFile file)
    {
        foreach (var document in ReadDocuments(file))
        {
            if (document.Root is not SequenceDataNode sequence)
                continue;

            foreach (var mapping in sequence.Sequence.OfType<MappingDataNode>())
            {
                yield return mapping;
            }
        }
    }

    /// <summary>
    ///     Parses a YAML file, or reports why it couldn't be and yields nothing. Fully read before returning, so a
    ///         failure part-way through a file loses the whole file rather than an arbitrary half.
    /// </summary>
    private List<DataNodeDocument> ReadDocuments(AssetFile file)
    {
        try
        {
            using var stream = file.Open();
            using var reader = new StreamReader(stream);
            return DataNodeParser.ParseYamlStream(reader).ToList();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _diagnostics.Warn($"{file.Path}: could not be read as YAML ({exception.Message.ReplaceLineEndings(" ")}); its prototypes are ignored.");
            return [];
        }
    }

    private static bool IsAbstract(MappingDataNode mapping)
    {
        return string.Equals(Scalar(mapping, "abstract"), "true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The parent ids, from either spelling (<c>parent: A</c> or <c>parent: [ A, B ]</c>), or null when none are stated.</summary>
    private static string[]? Parents(MappingDataNode mapping)
    {
        if (!mapping.TryGet("parent", out var parentNode) || parentNode.IsNull)
            return null;

        return parentNode switch
        {
            ValueDataNode parent => [parent.Value],
            SequenceDataNode sequence => sequence.Sequence.OfType<ValueDataNode>().Select(node => node.Value).ToArray(),
            _ => null,
        };
    }

    /// <summary>
    ///     The parent ids for one variant, where <c>parent</c> may itself be a <c>!type:CreateVariants</c> node using
    ///         either <c>values</c> (one id) or <c>sequences</c> (a list of ids).
    /// </summary>
    private static string[]? VariantParents(MappingDataNode mapping, int variantIndex)
    {
        if (!mapping.TryGet("parent", out var parentNode) || parentNode.IsNull)
            return null;

        if (parentNode is not MappingDataNode variants || variants.Tag != CreateVariantsTag)
            return ParentIds(parentNode);

        if (variants.TryGet("sequences", out SequenceDataNode? sequences)
            && variantIndex < sequences.Sequence.Count)
        {
            if (sequences.Sequence[variantIndex] is SequenceDataNode row)
                return row.Sequence.OfType<ValueDataNode>().Select(node => node.Value).ToArray();
            if (sequences.Sequence[variantIndex] is ValueDataNode value)
                return [value.Value];
        }

        if (variants.TryGet("values", out SequenceDataNode? values) && variantIndex < values.Sequence.Count)
        {
            if (values.Sequence[variantIndex] is ValueDataNode value)
                return [value.Value];
        }

        return null;
    }

    private static string[]? ParentIds(DataNode parentNode)
    {
        return parentNode switch
        {
            ValueDataNode parent => [parent.Value],
            SequenceDataNode sequence => sequence.Sequence.OfType<ValueDataNode>().Select(node => node.Value).ToArray(),
            _ => null,
        };
    }

    private static string? VariantScalar(MappingDataNode mapping, string key, int variantIndex)
    {
        if (!mapping.TryGet(key, out var node) || node.IsNull)
            return null;

        if (node is MappingDataNode variants && variants.Tag == CreateVariantsTag)
        {
            if (variants.TryGet("values", out SequenceDataNode? values)
                && variantIndex < values.Sequence.Count
                && values.Sequence[variantIndex] is ValueDataNode value
                && !value.IsNull)
                return value.Value;

            return null;
        }

        return node is ValueDataNode scalar && !scalar.IsNull ? scalar.Value : null;
    }

    private static string[]? VariantValues(MappingDataNode variants)
    {
        if (!variants.TryGet("values", out SequenceDataNode? values))
            return null;

        return values.Sequence.OfType<ValueDataNode>().Select(node => node.Value).ToArray();
    }

    private static string? Scalar(MappingDataNode mapping, string key)
    {
        return mapping.TryGet(key, out ValueDataNode? value) && !value.IsNull ? value.Value : null;
    }

    private readonly record struct PendingPartial(MappingDataNode Mapping, bool PartialOnly, string Path);
}
