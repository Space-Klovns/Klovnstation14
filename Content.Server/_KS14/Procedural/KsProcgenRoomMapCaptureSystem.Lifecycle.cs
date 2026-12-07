using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Value;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomMapCaptureSystem
{
    private static bool TryReadSourceLifecycle(MappingDataNode root, MappingDataNode row,
        out KsProcgenMapEntityLifecycle? lifecycle, out KsProcgenIssue? issue)
    {
        lifecycle = null; issue = null;
        var metadata = root.Get<MappingDataNode>("meta");
        var format = metadata.Get<ValueDataNode>("format").AsInt();
        // Format six defaults to post-init when the global flag is absent. Format seven
        // uses per-entity flags; the obsolete global flag has no effect on its loading.
        var initialized = format == 6;
        var state = format == 6 ? metadata : row;
        var key = format == 6 ? "postmapinit" : "mapInit";
        if (state.Has(key) && !Boolean(state, key, out initialized)) return Invalid(out issue);
        var paused = !initialized;
        if (format == 7 && row.Has("paused") && !Boolean(row, "paused", out paused)) return Invalid(out issue);
        lifecycle = new(initialized, paused);
        return true;

        static bool Boolean(MappingDataNode node, string field, out bool value)
        {
            value = false;
            return node.TryGet<ValueDataNode>(field, out var scalar) && !scalar.IsNull && bool.TryParse(scalar.Value, out value);
        }
        static bool Invalid(out KsProcgenIssue? failure) => Reject("InvalidRoomEntityLifecycle",
            "Native map lifecycle flags must be scalar boolean values.", out failure);
    }
}
