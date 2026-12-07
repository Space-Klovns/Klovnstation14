using Content.Shared._KS14.Procedural;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenPrototypeManifestSystem
{
    /// <summary>Observe static Sprite images from the resolved declaration available on a server.</summary>
    private static bool TryObserveDeclaredSprite(SequenceDataNode components, PrototypeContext context,
        CaptureWork work, out KsProcgenIssue? issue)
    {
        issue = null;
        foreach (var entry in components)
        {
            if (!work.SpendValidation()) return Failed(work.IssueCode!, out issue);
            if (entry is not MappingDataNode sprite || !sprite.TryGet<ValueDataNode>("type", out var name) || name.Value != "Sprite")
                continue;
            return TryObserveSpriteImages(sprite, defaults: null, work.SpendValidation, context.ObserveResource, out issue);
        }
        return true;
    }

    internal static bool TryObserveSpriteImages(MappingDataNode sprite, MappingDataNode? defaults,
        Func<bool> spend, Action<KsProcgenResourceReference> observe, out KsProcgenIssue? issue)
    {
        if (!spend()) return Failed("DeclaredSpriteObservationBudget", out issue);
        if (!TryScalar(OwnerOf("sprite"), "sprite", out var baseRsi))
            return Failed("InvalidDeclaredSpriteBase", out issue);
        if (baseRsi != null && !ObserveImage(baseRsi, KsProcgenResourceReferenceKind.Rsi, state: null, observe))
            return Failed("InvalidDeclaredSpritePath", out issue);
        var owner = OwnerOf("layers");
        if (!owner.TryGet("layers", out var layerNode))
            return ObserveLayer(OwnerOf("state"), OwnerOf("texture"), baseRsi, spend, observe, isInline: true, out issue);
        if (layerNode is not SequenceDataNode layers || layers.IsNull)
            return Failed("InvalidDeclaredSpriteLayers", out issue);
        if (layers.Count == 0)
            return ObserveLayer(OwnerOf("state"), OwnerOf("texture"), baseRsi, spend, observe, isInline: true, out issue);
        foreach (var layer in layers)
        {
            if (layer is not MappingDataNode mapping || mapping.IsNull)
                return Failed("InvalidDeclaredSpriteLayer", out issue);
            if (!ObserveLayer(mapping, mapping, baseRsi, spend, observe, isInline: false, out issue)) return false;
        }
        issue = null;
        return true;

        MappingDataNode OwnerOf(string field) => sprite.Has(field) ? sprite : defaults ?? sprite;
    }

    private static bool ObserveLayer(MappingDataNode stateOwner, MappingDataNode textureOwner, string? baseRsi,
        Func<bool> spend, Action<KsProcgenResourceReference> observe, bool isInline, out KsProcgenIssue? issue)
    {
        issue = null;
        if (!spend()) return Failed("DeclaredSpriteObservationBudget", out issue);
        string? ownRsi = null;
        if ((!isInline && !TryScalar(stateOwner, "sprite", out ownRsi)) ||
            !TryScalar(stateOwner, "state", out var state) || !TryScalar(textureOwner, "texture", out var texture))
            return Failed("InvalidDeclaredSpriteLayer", out issue);
        var rsi = ownRsi ?? baseRsi;
        if (state != null && rsi == null) return Failed("MissingDeclaredSpriteRsi", out issue);
        if (state != null || ownRsi != null)
        {
            if (!ObserveImage(rsi!, KsProcgenResourceReferenceKind.Rsi, state, observe))
                return Failed("InvalidDeclaredSpritePath", out issue);
        }
        // Native layers use the RSI state when a texture and state are both declared.
        if (state == null && texture != null && !ObserveImage(texture, KsProcgenResourceReferenceKind.Path, state: null, observe))
            return Failed("InvalidDeclaredSpritePath", out issue);
        return true;
    }

    private static bool TryScalar(MappingDataNode mapping, string key, out string? value)
    {
        value = null;
        if (!mapping.TryGet(key, out var node) || node.IsNull) return true;
        if (node is not ValueDataNode scalar || scalar.Tag != null) return false;
        if (!string.IsNullOrWhiteSpace(scalar.Value)) value = scalar.Value;
        return true;
    }

    private static bool ObserveImage(string path, KsProcgenResourceReferenceKind kind, string? state, Action<KsProcgenResourceReference> observe)
    {
        if (path.Length > 1024 || path.EndsWith('/')) return false;
        var rooted = path.StartsWith('/') ? path : "/Textures/" + path;
        if (!TryResourcePath(rooted, out var canonical)) return false;
        observe(new(kind, canonical!, state));
        return true;
    }

    private static bool Failed(string code, out KsProcgenIssue? issue)
    {
        issue = new(code, "A resolved Sprite image declaration could not be captured.");
        return false;
    }
}
