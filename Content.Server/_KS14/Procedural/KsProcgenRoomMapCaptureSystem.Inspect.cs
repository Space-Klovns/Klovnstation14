using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.EntitySerialization;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomMapCaptureSystem
{
    private bool TryInspect(string path, byte[] bytes, string hash, KsProcgenRoomMapCaptureLimits limits,
        CancellationToken cancellationToken, ref int nodes, ref int entities,
        DecodeWork decodeWork, out KsProcgenCapturedRoomMap? captured, out KsProcgenIssue? issue)
    {
        captured = null; issue = null;
        var text = new UTF8Encoding(false, true).GetString(bytes);
        using var reader = new StringReader(text);
        if (!TryReadMapDocument(reader, limits, ref nodes, cancellationToken, out var root, out issue)) return false;
        if (!root!.TryGet<MappingDataNode>("meta", out var meta) || !Integer(meta, "format", out var format) || format is not (6 or 7))
        { issue = new("UnsupportedRoomMapFormat", "Static room capture currently supports map formats 6 and 7."); return false; }
        if (!root.TryGet<MappingDataNode>("tilemap", out var tileMap) || !root.TryGet<SequenceDataNode>("entities", out var groups))
        { issue = new("InvalidRoomMapStructure", "Map resources require tile and entity tables."); return false; }
        if (!TryReadTileAliases(tileMap, out var tileAliases, out issue))
            return false;
        var entityIds = new List<string>();
        var components = new HashSet<string>(StringComparer.Ordinal);
        var uids = new HashSet<int>(); var fileEntities = 0;
        var grids = new List<KsProcgenCapturedMapGrid>();
        foreach (var groupNode in groups)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (groupNode is not MappingDataNode group || !group.TryGet<ValueDataNode>("proto", out var proto) ||
                proto.Value != string.Empty && !Id(proto.Value) || !group.TryGet<SequenceDataNode>("entities", out var rows))
            { issue = new("InvalidRoomMapEntityGroup", "Each entity group requires a prototype reference and entity rows."); return false; }
            if (proto.Value != string.Empty) entityIds.Add(proto.Value);
            if (proto.Value != string.Empty && ProtoMan.TryIndex<EntityPrototype>(proto.Value, out var prototype) &&
                prototype.TryComp<MapGridComponent>(out _, Factory))
            { issue = new("UnsupportedInheritedRoomMapGrid", "Static grid decoding requires explicit source grid data, not inherited grid defaults."); return false; }
            foreach (var rowNode in rows)
            {
                if (++entities > limits.MaximumEntities)
                { issue = new("RoomMapEntityBudget", "Cumulative entity declarations exceed the capture allowance."); return false; }
                fileEntities++;
                if (rowNode is not MappingDataNode row || !Integer(row, "uid", out var uid) || uid < 1 || !uids.Add(uid))
                { issue = new("InvalidRoomMapEntityUid", "Map-local entity IDs must be positive and unique within the resource."); return false; }
                if (!row.TryGet<SequenceDataNode>("components", out var entries))
                {
                    if (!row.Has("components")) continue;
                    issue = new("InvalidRoomMapComponents", "Component overrides require a sequence."); return false;
                }
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var entry in entries)
                {
                    if (entry is not MappingDataNode component || !component.TryGet<ValueDataNode>("type", out var type) ||
                        !Id(type.Value) || !seen.Add(type.Value) || !KnownSourceComponent(type.Value))
                    { issue = new("UnsupportedRoomMapComponent", "Component override names must be unique registered or intentionally ignored types."); return false; }
                    components.Add(type.Value);
                    if (type.Value == "MapGrid")
                    {
                        if (!TryDecodeGrid(uid, component, tileAliases, decodeWork, cancellationToken, out var grid, out issue)) return false;
                        grids.Add(grid!);
                    }
                }
            }
        }
        captured = new(path, bytes, hash, format, fileEntities, entityIds, tileAliases.Values, components, grids);
        return true;
    }

    private static bool TryReadTileAliases(MappingDataNode tileMap, out Dictionary<int, string> aliases, out KsProcgenIssue? issue)
    {
        aliases = new();
        issue = null;
        foreach (var (key, value) in tileMap.Children)
        {
            if (!int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0 ||
                value is not ValueDataNode tile || !Id(tile.Value) || !aliases.TryAdd(index, tile.Value))
                return Reject("InvalidRoomMapTile", "Map tile bindings require bounded numeric IDs and explicit prototype names.", out issue);
        }
        return true;
    }

    internal static bool TryDecodeNativeGrid(MappingDataNode document, int gridId, IReadOnlySet<int> expectedMembers,
        out KsProcgenCapturedMapGrid? grid, out KsProcgenIssue? issue, CancellationToken cancellationToken)
    {
        grid = null;
        if (!document.TryGet<MappingDataNode>("meta", out var meta) ||
            !Integer(meta, "format", out var format) || format != EntitySerializer.MapFormatVersion ||
            !meta.TryGet<ValueDataNode>("category", out var category) || category.Value != nameof(FileCategory.Grid) ||
            !Integer(meta, "entityCount", out var count) || count != expectedMembers.Count ||
            !document.TryGet<SequenceDataNode>("grids", out var grids) || grids.Count != 1 ||
            grids[0] is not ValueDataNode gridValue || gridValue.Value != gridId.ToString(CultureInfo.InvariantCulture) ||
            !document.TryGet<MappingDataNode>("tilemap", out var tileMap) ||
            !document.TryGet<SequenceDataNode>("entities", out var groups))
            return Reject("HostImageInvalidNativeDocument", "The detached document must describe one exact native grid.", out issue);

        MappingDataNode? gridRow = null;
        var members = new HashSet<int>();
        foreach (var group in groups)
        {
            if (group is not MappingDataNode groupRow || !groupRow.TryGet<SequenceDataNode>("entities", out var rows))
                return Reject("HostImageInvalidNativeDocument", "The detached document requires native entity rows.", out issue);
            foreach (var entry in rows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (entry is not MappingDataNode row || !Integer(row, "uid", out var uid) ||
                    !expectedMembers.Contains(uid) || !members.Add(uid))
                    return Reject("HostImageSerializedMembershipMismatch", "A detached entity row is missing, foreign or repeated.", out issue);
                if (uid == gridId)
                    gridRow = row;
            }
        }
        if (members.Count != expectedMembers.Count)
            return Reject("HostImageSerializedMembershipMismatch", "The detached entity rows must match the captured subtree.", out issue);
        if (gridRow == null || !gridRow.TryGet<SequenceDataNode>("components", out var entries))
            return Reject("HostImageMissingGridData", "The serialized grid must contain a native grid component.", out issue);
        var components = entries.OfType<MappingDataNode>().Where(component =>
            component.TryGet<ValueDataNode>("type", out var type) && type.Value == "MapGrid").Take(2).ToArray();
        if (components.Length != 1)
            return Reject("HostImageMissingGridData", "The serialized grid must contain exactly one native grid component.", out issue);
        return TryReadTileAliases(tileMap, out var aliases, out issue) &&
            TryDecodeGrid(gridId, components[0], aliases, new DecodeWork(new()), cancellationToken, out grid, out issue);
    }

    private static bool TryReadMapDocument(TextReader reader, KsProcgenRoomMapCaptureLimits limits,
        ref int nodes, CancellationToken cancellationToken, out MappingDataNode? root, out KsProcgenIssue? issue)
    {
        root = null; issue = null;
        var success = KsProcgenYamlDocumentReader.TryRead(reader, Math.Max(0, limits.MaximumYamlNodes - nodes),
            limits.MaximumYamlDepth, limits.MaximumScalarCharacters, out var parsed, out var failure, out var parsedNodes,
            out _, cancellationToken: cancellationToken);
        nodes += parsedNodes;
        if (success && parsed is MappingDataNode mapping) { root = mapping; return true; }
        var issueCode = failure switch
        {
            KsProcgenYamlReadFailure.Alias => "UnsupportedRoomMapAlias",
            KsProcgenYamlReadFailure.NodeBudget => "RoomMapYamlNodeBudget",
            KsProcgenYamlReadFailure.DepthBudget => "RoomMapYamlDepthBudget",
            KsProcgenYamlReadFailure.ScalarBudget => "RoomMapScalarBudget",
            KsProcgenYamlReadFailure.Cancelled => "RoomMapCaptureCancelled",
            KsProcgenYamlReadFailure.KeyMetadata => "UnsupportedRoomMapKeyMetadata",
            _ => "InvalidRoomMapDocument",
        };
        issue = new(issueCode, "A room resource must contain one bounded mapping document with unique scalar keys and no anchors or aliases.");
        return false;
    }

    private static bool Integer(MappingDataNode node, string key, out int value)
    {
        value = 0;
        return node.TryGet<ValueDataNode>(key, out var scalar) && int.TryParse(scalar.Value, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static bool Id(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 256;
    private bool KnownSourceComponent(string name) => Factory.TryGetRegistration(name, out _) || Factory.IsIgnored(name);
}
