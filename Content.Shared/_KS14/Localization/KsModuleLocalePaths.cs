using System.Diagnostics.CodeAnalysis;

namespace Content.Shared._KS14.Localization;

/// <summary>
///     Where a private module's Fluent files are, and where the game reads them from:
///         <c>Prototypes/&lt;folder&gt;/Locale/&lt;culture&gt;/x.ftl</c> on disk is
///         <c>Locale/&lt;culture&gt;/&lt;folder&gt;/x.ftl</c> to the game. Paths are resource-relative, with forward
///         slashes and no leading one.
/// </summary>
/// <remarks>
///     The engine only reads Fluent files below <c>Locale/</c>. <see cref="KsModuleLocaleContentRoot"/> does the mapping
///         for a running game, and packaging uses the same one for the prototype-name cache.
/// </remarks>
public static class KsModuleLocalePaths
{
    public static readonly string[] ModuleFolders = ["_KsModule"];

    private const string Extension = ".ftl";

    public static string SourceRoot(string moduleFolder) => $"Prototypes/{moduleFolder}/Locale";

    /// <summary>The path the game reads a module's Fluent file at.</summary>
    public static bool TryGetLocalePath(string sourcePath, [NotNullWhen(true)] out string? localePath)
    {
        localePath = null;
        if (!sourcePath.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
            return false;

        // "Prototypes", the folder, "Locale", the culture, the rest.
        var parts = sourcePath.Split('/', 5);
        if (parts.Length < 5 || parts[0] != "Prototypes" || parts[2] != "Locale" || Array.IndexOf(ModuleFolders, parts[1]) < 0)
            return false;

        localePath = $"Locale/{parts[3]}/{parts[1]}/{parts[4]}";
        return true;
    }

    /// <summary>The module file behind a path under <c>Locale/</c>, if it is one a module could hold.</summary>
    public static bool TryGetSourcePath(string localePath, [NotNullWhen(true)] out string? sourcePath)
    {
        sourcePath = null;
        if (!localePath.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
            return false;

        // "Locale", the culture, the folder, the rest.
        var parts = localePath.Split('/', 4);
        if (parts.Length < 4 || parts[0] != "Locale" || Array.IndexOf(ModuleFolders, parts[2]) < 0)
            return false;

        sourcePath = $"{SourceRoot(parts[2])}/{parts[1]}/{parts[3]}";
        return true;
    }
}
