using System.IO;
using System.Security.Cryptography;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.ContentPack;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomMapCaptureSystem
{
    /// <summary>Read source metadata before binding a map to any project.</summary>
    public bool TryInspectResource(string path, out KsProcgenCapturedRoomMap? map, out KsProcgenIssue? issue,
        KsProcgenRoomMapCaptureLimits? limits = null, CancellationToken cancellationToken = default)
    {
        limits ??= new();
        return _readOperations.ObserveRead<KsProcgenCapturedRoomMap>(() =>
        {
            var success = InspectResource(path, limits, cancellationToken, out var result, out var failure);
            return (success, result, failure);
        }, out map, out issue, operation: "RoomMapInspection");
    }

    private bool InspectResource(string path, KsProcgenRoomMapCaptureLimits limits, CancellationToken cancellationToken,
        out KsProcgenCapturedRoomMap? map, out KsProcgenIssue? issue)
    {
        map = null;
        if (!ValidPath(path) || !Valid(limits))
            return Reject("InvalidRoomMapCaptureInput", "Inspection requires a canonical content map path and bounded capture limits.", out issue);
        try
        {
            int bytes = 0, nodes = 0, entities = 0;
            if (!TryReadRoomResource(path, limits, ref bytes, cancellationToken, out var data, out issue)) return false;
            cancellationToken.ThrowIfCancellationRequested();
            return TryInspect(path, data!, Convert.ToHexString(SHA256.HashData(data!)), limits, cancellationToken,
                ref nodes, ref entities, new DecodeWork(limits), out map, out issue);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Reject("RoomMapCaptureCancelled", "Room map inspection was cancelled.", out issue);
        }
        catch (Exception exception) when (exception is IOException or ArgumentException)
        {
            Log.Debug($"Room map inspection failed: {exception}");
            return Reject("InvalidRoomMapDocument", "Room map metadata could not be decoded.", out issue);
        }
    }

    private bool TryReadRoomResource(string path, KsProcgenRoomMapCaptureLimits limits, ref int bytesRead,
        CancellationToken cancellationToken, out byte[]? data, out KsProcgenIssue? issue)
    {
        data = null;
        issue = null;
        cancellationToken.ThrowIfCancellationRequested();
        if (!_resources.TryContentFileRead(path, out var stream))
            return Reject("MissingRoomMapSource", $"Bound content resource {path} is unavailable.", out issue);
        using (stream)
        using (var output = new MemoryStream())
        {
            var allowance = Math.Min(limits.MaximumFileBytes, limits.MaximumTotalBytes - bytesRead);
            var buffer = new byte[8192];
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = stream.Read(buffer, 0, Math.Min(buffer.Length, allowance - (int) output.Length + 1));
                if (read == 0) break;
                bytesRead += read;
                if (output.Length + read > allowance)
                    return Reject(bytesRead > limits.MaximumTotalBytes ? "RoomMapTotalByteBudget" : "RoomMapFileByteBudget",
                        "Map resource bytes exceed the capture allowance.", out issue);
                output.Write(buffer, 0, read);
            }
            cancellationToken.ThrowIfCancellationRequested();
            data = output.ToArray();
            return true;
        }
    }
}
