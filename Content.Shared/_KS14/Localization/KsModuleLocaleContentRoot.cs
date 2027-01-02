using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using Robust.Shared.ContentPack;
using Robust.Shared.Utility;

namespace Content.Shared._KS14.Localization;

/// <summary>
///     Shows private modules' Fluent files in the <c>/Locale/</c> tree (see <see cref="KsModuleLocalePaths"/>), so that
///         everything reading locale files finds them. Mount it at the resource root.
/// </summary>
/// <remarks>
///     It holds nothing: every request reads through to the module's files, so a localisation reload sees their current
///         contents.
/// </remarks>
public sealed class KsModuleLocaleContentRoot(IResourceManager resourceManager) : IContentRoot
{
    private const string LocaleFolder = "Locale";

    public void Mount()
    {
    }

    public bool TryGetFile(ResPath relPath, [NotNullWhen(true)] out Stream? stream)
    {
        stream = null;
        return KsModuleLocalePaths.TryGetSourcePath(relPath.CanonPath, out var sourcePath)
               && resourceManager.TryContentFileRead(new ResPath($"/{sourcePath}"), out stream);
    }

    public bool FileExists(ResPath relPath)
    {
        return KsModuleLocalePaths.TryGetSourcePath(relPath.CanonPath, out var sourcePath)
               && resourceManager.ContentFileExists(new ResPath($"/{sourcePath}"));
    }

    public IEnumerable<ResPath> FindFiles(ResPath path)
    {
        // Every resource search asks every root, and the search for the module files below asks this one again.
        var directory = path.CanonPath.TrimEnd('/');
        var everything = path == ResPath.Self;
        if (!everything && directory != LocaleFolder && !directory.StartsWith($"{LocaleFolder}/", StringComparison.Ordinal))
            return [];

        var found = new List<ResPath>();
        foreach (var moduleFolder in KsModuleLocalePaths.ModuleFolders)
        {
            // Listed in full before any is returned: a content root may hold a lock while it is being enumerated.
            var sources = resourceManager.ContentFindFiles(new ResPath($"/{KsModuleLocalePaths.SourceRoot(moduleFolder)}")).ToArray();
            foreach (var source in sources)
            {
                if (KsModuleLocalePaths.TryGetLocalePath(source.CanonPath.TrimStart('/'), out var localePath)
                    && (everything || localePath.StartsWith($"{directory}/", StringComparison.Ordinal)))
                    found.Add(new ResPath(localePath));
            }
        }

        return found;
    }

    public IEnumerable<string> GetRelativeFilePaths()
    {
        return FindFiles(ResPath.Self).Select(path => path.CanonPath);
    }
}
