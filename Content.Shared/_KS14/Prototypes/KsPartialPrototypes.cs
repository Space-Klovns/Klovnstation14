using Robust.Shared.ContentPack;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared._KS14.Prototypes;

/// <summary>
///     Which files hold partial prototypes, ones which combine with existing prototypes of the same id instead of
///         throwing a duplicate-id error (see <see cref="IPrototypeManager.PartialDirectory"/>).
/// </summary>
public static class KsPartialPrototypes
{
    /// <summary>
    ///     Every file under a folder of this name, at any depth below <c>/Prototypes/</c>, is partial without being
    ///         listed.
    /// </summary>
    public const string FolderName = "Partials";

    /// <summary>
    ///     Every file ending in this, in any folder below <c>/Prototypes/</c>, is partial without being listed.
    /// </summary>
    public const string FileSuffix = ".partial.yml";

    /// <summary>
    ///     Partial files or directories which <see cref="IsPartialFile"/> does not cover. Kept narrow on purpose:
    ///         anywhere listed here, an accidental duplicate id silently merges rather than failing the load.
    /// </summary>
    public static readonly ResPath[] ListedPaths = [];

    /// <summary>
    ///     Searched for files which <see cref="IsPartialFile"/> covers.
    /// </summary>
    private static readonly ResPath[] SearchedPaths = [
        new("/Prototypes/"),
        new("/Audio/_KsModule/"),
        new("/Maps/_KsModule/"),
    ];

    /// <summary>
    ///     Whether a resource path is partial by its name alone: it lies inside a <see cref="FolderName"/> folder or
    ///         ends in <see cref="FileSuffix"/>. Shared with packaging, which must treat the same files as partial.
    /// </summary>
    public static bool IsPartialFile(string path)
    {
        return path.EndsWith(FileSuffix, StringComparison.Ordinal)
               || path.Contains(ResPath.Separator + FolderName + ResPath.Separator, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Tells the prototype manager which files are partial. Call before prototypes load, which is the only time it
    ///         reads this.
    /// </summary>
    public static void Register(IResourceManager resourceManager, IPrototypeManager prototypeManager)
    {
        foreach (var searchedPath in SearchedPaths)
        {
            foreach (var path in resourceManager.ContentFindFiles(searchedPath))
            {
                if (IsPartialFile(path.CanonPath))
                    prototypeManager.PartialFile(path, 0);
            }
        }

        foreach (var listedPath in ListedPaths)
        {
            if (string.IsNullOrEmpty(listedPath.Extension))
                prototypeManager.PartialDirectory(listedPath, 0);
            else
                prototypeManager.PartialFile(listedPath, 0);
        }
    }
}
