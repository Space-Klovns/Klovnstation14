using Content.Shared._KS14.Localization;

namespace Content.Packaging._KS14.Localization;

/// <summary>
///     Which resource files feed the prototype-name cache. Paths are resource-relative with forward slashes, as
///         packaging sees them (<c>Prototypes/_KS14/foo.yml</c>, no leading slash).
/// </summary>
/// <remarks>
///     The development-time generator and the packaging pass both select inputs with <see cref="IsSource"/>, so the
///         cache a build writes and the one a package carries are compiled from the same set.
/// </remarks>
public static class KsPrototypeNameCacheSources
{
    public const string LocaleRoot = "Locale/";
    public const string PrototypeRoot = "Prototypes/";

    /// <summary>Prototypes a private module overrides wholesale, applied after every normal prototype.</summary>
    public const string ReplacementRoot = "_KsModule_ReplacedPrototypes/";

    /// <summary>Lists of paths whose prototypes are not spawnable (treated as abstract).</summary>
    public const string IgnoredRoot = "IgnoredPrototypes/";

    /// <summary>
    ///     A language the client may choose is advertised by this file existing for it; see the generator for why
    ///         the cache needs the list.
    /// </summary>
    private const string CultureMarkerSuffix = "/_KS14/Localization/options.ftl";

    /// <summary>The top-level resource folders that hold sources, for walking a resource directory.</summary>
    public static readonly string[] Directories =
    [
        "Prototypes",
        "Locale",
        "IgnoredPrototypes",
        "_KsModule_ReplacedPrototypes",
    ];

    public static bool IsSource(string path)
    {
        return IsLocale(path) || IsPrototypeFile(path) || IsReplacement(path) || IsIgnoreList(path);
    }

    /// <summary>The path the game reads a locale file at, which for a private module's file is not where it is kept.</summary>
    public static string LocalePath(string path)
    {
        return KsModuleLocalePaths.TryGetLocalePath(path, out var localePath) ? localePath : path;
    }

    public static bool IsLocale(string path)
    {
        return LocalePath(path).StartsWith(LocaleRoot, StringComparison.Ordinal)
               && path.EndsWith(".ftl", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A normal prototype file (not a replacement).</summary>
    public static bool IsPrototypeFile(string path)
    {
        return path.StartsWith(PrototypeRoot, StringComparison.Ordinal) && IsYaml(path);
    }

    public static bool IsReplacement(string path)
    {
        return path.StartsWith(ReplacementRoot, StringComparison.Ordinal) && IsYaml(path);
    }

    public static bool IsIgnoreList(string path)
    {
        return path.StartsWith(IgnoredRoot, StringComparison.Ordinal) && IsYaml(path);
    }

    /// <summary>
    ///     The culture directory name of a language-marker file (<c>Locale/ru-RU/_KS14/Localization/options.ftl</c>
    ///         gives <c>ru-RU</c>), or null for any other path.
    /// </summary>
    public static string? MarkedCulture(string path)
    {
        path = LocalePath(path);
        if (!path.StartsWith(LocaleRoot, StringComparison.Ordinal) || !path.EndsWith(CultureMarkerSuffix, StringComparison.Ordinal))
            return null;

        var culture = path.Split('/')[1];
        return culture.Length == 0 ? null : culture;
    }

    /// <summary>The culture directory a locale file sits in (<c>Locale/ru-RU/x.ftl</c> gives <c>ru-RU</c>).</summary>
    public static string? LocaleCulture(string path)
    {
        path = LocalePath(path);
        if (!path.StartsWith(LocaleRoot, StringComparison.Ordinal))
            return null;

        var parts = path.Split('/');
        return parts.Length > 2 && parts[1].Length > 0 ? parts[1] : null;
    }

    private static bool IsYaml(string path)
    {
        return path.EndsWith(".yml", StringComparison.OrdinalIgnoreCase);
    }
}
