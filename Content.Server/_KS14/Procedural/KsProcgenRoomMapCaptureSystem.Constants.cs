using System.Linq;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Procedural;

/// <summary>A pinned map asset and checked occupied source mask. Ports are matched declarations.</summary>
public sealed record KsProcgenConstantSourceBinding(string AreaId, string RegionId, string RoomAssetId,
    string SourceSha256, Vector2i Origin, int QuarterTurns, KsProcgenRoomMapNativeMask SourceMask);

public sealed partial class KsProcgenRoomMapCaptureSystem
{
    private static bool TryBindConstantSources(KsProcgenProjectSpec project, KsProcgenRoomMapManifest source,
        IReadOnlyList<KsProcgenRoomMapNativeMask> masks, int maximumProbes, ref int probes,
        CancellationToken cancellationToken, out IReadOnlyList<KsProcgenConstantSourceBinding>? constants,
        out KsProcgenIssue? issue)
    {
        constants = null;
        issue = null;
        var maskByRoom = masks.ToDictionary(mask => mask.RoomAssetId, StringComparer.Ordinal);
        var bindingByRoom = source.Bindings.ToDictionary(binding => binding.RoomAssetId, StringComparer.Ordinal);
        var result = new List<KsProcgenConstantSourceBinding>();
        foreach (var (areaId, area) in project.Areas.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        foreach (var region in area.Request.ConstantRegions.OrderBy(region => region.Id, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (probes++ >= maximumProbes) return ConstantBudget(out issue);
            if (project.Layouts == null || !project.Layouts.Rooms.TryGetValue(region.SourceId, out var asset) ||
                !maskByRoom.TryGetValue(region.SourceId, out var mask) || !bindingByRoom.TryGetValue(region.SourceId, out var binding))
                return Reject("ConstantRoomMapSourceRequired", $"Constant {areaId}/{region.Id} must name a bound room asset.", out issue);
            if (!Fingerprint(region.ContentFingerprint, out var expected) ||
                !string.Equals(expected, binding.Sha256, StringComparison.OrdinalIgnoreCase))
                return Reject("ConstantRoomMapFingerprintMismatch", $"Constant {areaId}/{region.Id} has different captured map bytes.", out issue);
            if (region.LocalCells.Count != mask.Cells.Count)
                return Reject("ConstantRoomMapMaskMismatch", $"Constant {areaId}/{region.Id} needs the exact room-local mask.", out issue);
            foreach (var cell in region.LocalCells)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (probes++ >= maximumProbes) return ConstantBudget(out issue);
                if (!mask.Cells.Contains(cell + mask.SourceOrigin))
                    return Reject("ConstantRoomMapMaskMismatch", $"Constant {areaId}/{region.Id} needs the exact room-local mask.", out issue);
            }
            if (region.Ports.Count != asset.Ports.Count)
                return Reject("ConstantRoomMapPortsMismatch", $"Constant {areaId}/{region.Id} needs the room asset's entrance declarations.", out issue);
            var assetPorts = new Dictionary<string, KsProcgenRoomPortSpec>(StringComparer.Ordinal);
            foreach (var port in asset.Ports)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (probes++ >= maximumProbes) return ConstantBudget(out issue);
                assetPorts.Add(port.Id, port);
            }
            foreach (var port in region.Ports)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (probes++ >= maximumProbes) return ConstantBudget(out issue);
                if (!assetPorts.TryGetValue(port.Id, out var sourcePort) || sourcePort.Threshold != port.Threshold ||
                    sourcePort.OutwardNormal != port.OutwardNormal)
                    return Reject("ConstantRoomMapPortsMismatch", $"Constant {areaId}/{region.Id} needs the room asset's entrance declarations.", out issue);
            }
            result.Add(new(areaId, region.Id, region.SourceId, binding.Sha256, region.Origin, region.QuarterTurns, mask));
        }
        constants = result.AsReadOnly();
        return true;
    }

    private static bool ConstantBudget(out KsProcgenIssue? issue) =>
        Reject("RoomMapMaskProbeBudget", "Constant source matching exhausted the shared cell allowance.", out issue);
}
