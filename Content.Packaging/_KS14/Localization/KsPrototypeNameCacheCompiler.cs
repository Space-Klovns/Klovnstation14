using System.Globalization;
using System.Text;
using Content.Shared._KS14.Localization;
using Content.Shared.Localizations;
using Linguini.Bundle;
using Linguini.Bundle.Builder;
using Linguini.Syntax.Parser;
using Robust.Packaging.AssetProcessing;

namespace Content.Packaging._KS14.Localization;

/// <summary>
///     Compiles the prototype-name cache (<see cref="KsPrototypeNameCache"/>) from the YAML and Fluent resource files.
/// </summary>
/// <remarks>
///     <para>
///         The compile is a pure function of its inputs: the same files in any order give byte-identical output, which
///             is what lets the generator fingerprint inputs and skip work, and lets packaging and development builds agree.
///     </para>
///     <para>
///         Problems in the content (see <see cref="KsLocalizationDiagnostics"/>) never throw. The only thing that does
///             is a compile that can't produce a meaningful cache at all, which is an <see cref="InvalidDataException"/>:
///             there are no English resources, the baseline every other culture falls back to.
///     </para>
/// </remarks>
public static class KsPrototypeNameCacheCompiler
{
    /// <inheritdoc cref="KsPrototypeNameCacheSources.IsSource"/>
    public static bool IsSource(string path) => KsPrototypeNameCacheSources.IsSource(path);

    /// <param name="sources">Every file <see cref="IsSource"/> accepts, in any order.</param>
    /// <param name="diagnostics">Receives what was wrong with the content. Pass null to discard it.</param>
    /// <exception cref="InvalidDataException">There are no English localisation resources.</exception>
    public static byte[] Compile(IEnumerable<AssetFile> sources, KsLocalizationDiagnostics? diagnostics = null)
    {
        diagnostics ??= new KsLocalizationDiagnostics();
        var files = sources.OrderBy(file => file.Path, StringComparer.Ordinal).ToArray();

        var prototypes = KsPrototypeYamlReader.Read(files, diagnostics);
        KsPrototypeLocalizationResolver.ResolveInheritedFields(prototypes, diagnostics);

        var bundles = ReadCultures(files, diagnostics);
        if (!bundles.TryGetValue(ContentLocalizationManager.DefaultCultureName, out var english))
            throw new InvalidDataException("The name-cache compiler requires English localization resources.");

        var tables = new Dictionary<string, Dictionary<string, KsPrototypeTranslation>>(StringComparer.Ordinal);
        foreach (var culture in AdvertisedCultures(files, bundles, diagnostics))
        {
            var native = bundles[culture];
            var isDefault = culture == ContentLocalizationManager.DefaultCultureName;
            var translations = new Dictionary<string, KsPrototypeTranslation>(StringComparer.Ordinal);
            foreach (var prototype in prototypes.Values.Where(prototype => !prototype.Abstract))
            {
                translations.Add(prototype.Id, KsPrototypeLocalizationResolver.Resolve(prototype, prototypes, isDefault,
                    key => Format(native, culture, key, diagnostics),
                    key => Format(english, ContentLocalizationManager.DefaultCultureName, key, diagnostics)));
            }

            tables.Add(culture, translations);
        }

        return Write(tables);
    }

    /// <summary>
    ///     The cultures to compile a table for: English, and every culture whose directory carries the
    ///         <c>_KS14/Localization/options.ftl</c> marker, i.e. the languages a client can pick. Other cultures that have
    ///         Fluent files (an engine one a mod ships) are left to the runtime.
    /// </summary>
    private static IEnumerable<string> AdvertisedCultures(
        AssetFile[] files, Dictionary<string, CulturePatterns> bundles, KsLocalizationDiagnostics diagnostics)
    {
        var cultures = new SortedSet<string>(StringComparer.Ordinal) { ContentLocalizationManager.DefaultCultureName };
        foreach (var file in files)
        {
            if (KsPrototypeNameCacheSources.MarkedCulture(file.Path) is not { } directory)
                continue;

            if (TryGetCultureName(directory, file.Path, diagnostics) is { } culture && bundles.ContainsKey(culture))
                cultures.Add(culture);
        }

        return cultures;
    }

    private static byte[] Write(Dictionary<string, Dictionary<string, KsPrototypeTranslation>> cultures)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write(KsPrototypeNameCache.Magic);
        writer.Write(KsPrototypeNameCache.Version);
        writer.Write(cultures.Count);
        foreach (var (culture, translations) in cultures.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            writer.Write(culture);
            writer.Write(translations.Count);
            foreach (var (prototypeId, translation) in translations.OrderBy(entry => entry.Key, StringComparer.Ordinal))
            {
                writer.Write(prototypeId);
                writer.Write(translation.Name);
                writer.Write(translation.Description);
            }
        }

        writer.Flush();
        return stream.ToArray();
    }

    /// <summary>
    ///     One Fluent bundle (plus the index of what it defines itself) per culture directory. Files are layered in path
    ///         order, later ones overriding earlier ones, as the engine does.
    /// </summary>
    private static Dictionary<string, CulturePatterns> ReadCultures(AssetFile[] files, KsLocalizationDiagnostics diagnostics)
    {
        var bundles = new Dictionary<string, CulturePatterns>(StringComparer.Ordinal);
        foreach (var group in files.Where(file => KsPrototypeNameCacheSources.IsLocale(file.Path))
                     .OrderBy(file => KsPrototypeNameCacheSources.LocalePath(file.Path), StringComparer.Ordinal)
                     .GroupBy(file => KsPrototypeNameCacheSources.LocaleCulture(file.Path), StringComparer.Ordinal))
        {
            if (group.Key == null || TryGetCultureName(group.Key, group.First().Path, diagnostics) is not { } culture)
                continue;

            var bundle = LinguiniBuilder.Builder().CultureInfo(CultureInfo.GetCultureInfo(culture))
                .SkipResources().SetUseIsolating(false).UncheckedBuild();
            var index = new KsFluentMessageIndex();
            foreach (var file in group)
            {
                using var stream = file.Open();
                using var reader = new StreamReader(stream);
                var source = reader.ReadToEnd();
                index.AddResource(source);
                bundle.AddResourceOverriding(new LinguiniParser(source).Parse());
            }

            // Two directories can name one culture (en-US and en-us); the second layers over the first.
            if (bundles.TryGetValue(culture, out var existing))
                diagnostics.Warn($"Locale directories {group.Key} and {existing.Directory} are the same culture, {culture}; only the first is used.");
            else
                bundles.Add(culture, new CulturePatterns(bundle, index, group.Key));
        }

        return bundles;
    }

    private static string? TryGetCultureName(string directory, string path, KsLocalizationDiagnostics diagnostics)
    {
        try
        {
            return CultureInfo.GetCultureInfo(directory).Name;
        }
        catch (CultureNotFoundException)
        {
            diagnostics.Warn($"{path}: {directory} is not a culture name; its resources are ignored.");
            return null;
        }
    }

    /// <summary>
    ///     The text of a key in one culture, or null when that culture doesn't define it. A message Fluent can't format
    ///         is reported and counts as undefined, so the resolver falls back to the next source.
    /// </summary>
    private static string? Format(CulturePatterns culture, string cultureName, string key, KsLocalizationDiagnostics diagnostics)
    {
        if (!culture.Index.HasPattern(key))
            return null;

        var dot = key.IndexOf('.');
        var id = dot < 0 ? key : key[..dot];
        var attribute = dot < 0 ? null : key[(dot + 1)..];
        try
        {
            if (culture.Bundle.TryGetMessage(id, attribute, null, out var errors, out var value))
                return value;

            diagnostics.Warn($"{cultureName}: cannot format {key}: {string.Join(", ", errors)}");
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            diagnostics.Warn($"{cultureName}: cannot format {key}: {exception.Message.ReplaceLineEndings(" ")}");
        }

        return null;
    }

    private sealed record CulturePatterns(FluentBundle Bundle, KsFluentMessageIndex Index, string Directory);
}
