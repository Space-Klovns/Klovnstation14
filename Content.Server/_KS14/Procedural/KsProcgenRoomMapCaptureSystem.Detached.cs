using System.Threading;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomMapCaptureSystem
{
    /// <summary>Inspect owned map snapshots without mounting, reopening or overwriting VFS content.</summary>
    private bool TryCaptureDetachedObservedCore(KsProcgenProject project, IReadOnlyDictionary<string, string> sourceBindings,
        IReadOnlyDictionary<string, byte[]> maps, out KsProcgenRoomMapManifest? manifest, out KsProcgenIssue? issue,
        KsProcgenRoomMapCaptureLimits? limits = null, CancellationToken cancellationToken = default,
        KsProcgenPrototypeManifest? definitions = null)
    {
        manifest = null; issue = null; limits ??= new();
        if (maps == null || !Valid(limits) || maps.Count > limits.MaximumFiles)
        { issue = new("InvalidDetachedRoomMaps", "Detached room inputs require bounded maps and capture limits."); return false; }
        try
        {
            var owned = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var bytes = 0;
            foreach (var (path, data) in maps)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!ValidPath(path) || data == null || data.Length > limits.MaximumFileBytes ||
                    data.Length > limits.MaximumTotalBytes - bytes)
                { issue = new("DetachedRoomMapByteBudget", "Detached paths and per-file/cumulative bytes must remain within capture limits."); return false; }
                bytes += data.Length; owned.Add(path, (byte[]) data.Clone());
            }
            return TryCaptureCore(project, sourceBindings, out manifest, out issue, limits, cancellationToken, null, owned, definitions);
        }
        catch (OperationCanceledException)
        { issue = new("RoomMapCaptureCancelled", "Detached room-map capture was cancelled."); return false; }
        catch (Exception exception)
        { Log.Debug($"Detached map capture failed: {exception}"); issue = new("InvalidDetachedRoomMaps", "Detached maps could not be captured."); return false; }
    }
}
