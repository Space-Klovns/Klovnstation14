using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

/// <summary>
/// Source files encode absent map IDs through an invalid owning entity; captured prototype
/// images use nullspace. These are non-null defaults, distinct from nullable null and live aliases.
/// Prototype-only capture keeps its separate strict invalid-world-default policy.
/// </summary>
internal static class KsProcgenSourceReferenceDefaults
{
    internal static bool IsDefault(KsProcgenMapReferenceKind kind, ValueDataNode node) =>
        !node.IsNull && Enum.IsDefined(kind) &&
        (node.Value == "invalid" || kind == KsProcgenMapReferenceKind.Map && node.Value == "nullspace");
}
