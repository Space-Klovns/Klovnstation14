using System.Globalization;
using System.IO;
using Content.Shared._KS14.Integrity;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Integrity.Probes;

// G. User data semantics.
//
// The reference launcher can replace the user data directory with an in-memory file system, so that nothing
// content writes survives the session. That file system answers the calls content normally makes. It answers
// unusual ones differently from the engine's provider, which is a thin layer over the runtime's file calls.
// Every difference below follows from reading the two side by side; none depends on the operating system.

/// <summary>
///     What the user data probes share: the on-disk check, scratch names, and tidying up.
/// </summary>
internal abstract class KsIntegrityUserDataProbe : KsIntegrityProbe
{
    // Once per session and when asked. Never per frame: most of these touch the disk.
    public override KsIntegrityCadence Cadence => KsIntegrityCadence.Startup;

    protected sealed override void Run(KsIntegrityProbeContext context)
    {
        if (!context.Surface.UserDataIsDiskBacked)
        {
            // An integration test's or a replay's in-memory provider. It differs from the on-disk one honestly.
            context.Report(Id, KsIntegrityFindingCode.UserDataNotDiskBacked, KsIntegritySeverity.Info, null);
            return;
        }

        RunOnDisk(context);
    }

    protected abstract void RunOnDisk(KsIntegrityProbeContext context);

    /// <summary>
    ///     A path at the root of user data that no earlier run has used, under a name that says nothing.
    /// </summary>
    protected static ResPath ScratchPath(KsIntegrityProbeContext context, string extension)
    {
        var counter = context.ScratchCounter++;
        var stamp = context.Surface.GetTimestamp() & 0xFFFFFF;
        return new ResPath($"/ks_cache_{stamp.ToString("x", CultureInfo.InvariantCulture)}_{counter.ToString(CultureInfo.InvariantCulture)}{extension}");
    }

    protected static void DeleteQuietly(KsIntegrityProbeContext context, ResPath path)
    {
        try
        {
            context.Surface.UserDataDelete(path);
        }
        catch (Exception exception)
        {
            context.CheckException(exception);
        }
    }

    /// <summary>
    ///     A user data call failed in a way neither the engine's provider nor the launcher's replacement does: a
    ///         full disk, a locked file. Says nothing about tampering.
    /// </summary>
    protected void ReportUnexpected(KsIntegrityProbeContext context, string step, Exception exception)
    {
        context.Report(Id,
            KsIntegrityFindingCode.UserDataUnexpectedFailure,
            KsIntegritySeverity.Info,
            step + ":" + exception.GetType().FullName);
        context.CheckException(exception);
    }

    protected static void WriteBytes(KsIntegrityProbeContext context, ResPath path, int count)
    {
        using var stream = context.Surface.UserDataOpen(path, FileMode.Create, FileAccess.Write, FileShare.None);
        stream.Write(new byte[count], 0, count);
    }
}

/// <summary>
///     G1. Asks whether a file exists under a directory that does not. The engine answers no. The replacement
///         looks the parent up first and throws. Writes nothing.
/// </summary>
internal sealed class KsIntegrityUserDataExistsProbe : KsIntegrityUserDataProbe
{
    public override KsIntegrityProbeId Id => KsIntegrityProbeId.UserDataExistsUnderMissingDirectory;

    protected override void RunOnDisk(KsIntegrityProbeContext context)
    {
        var path = ScratchPath(context, string.Empty) / "entry";

        try
        {
            if (!context.Surface.UserDataExists(path))
                return;

            context.Report(Id, KsIntegrityFindingCode.UserDataUnexpectedFailure, KsIntegritySeverity.Info, "exists:true");
        }
        catch (Exception exception)
        {
            context.Report(Id,
                KsIntegrityFindingCode.UserDataSemanticsDiffer,
                KsIntegritySeverity.Definitive,
                "exists-threw:" + exception.GetType().FullName);
            context.CheckException(exception);
        }
    }
}

/// <summary>
///     G2. Opens a file that does not exist, for reading. The engine throws. The replacement never looks at the
///         file mode for a missing file: it creates one and returns a stream.
/// </summary>
internal sealed class KsIntegrityUserDataOpenMissingProbe : KsIntegrityUserDataProbe
{
    public override KsIntegrityProbeId Id => KsIntegrityProbeId.UserDataOpenMissingFile;

    protected override void RunOnDisk(KsIntegrityProbeContext context)
    {
        var path = ScratchPath(context, ".tmp");

        try
        {
            // A file left there by an earlier run that never tidied up opens on any client: it proves nothing.
            if (context.Surface.UserDataExists(path))
                return;

            string? streamTypeName;
            using (var stream = context.Surface.UserDataOpen(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                streamTypeName = stream.GetType().FullName;
            }

            context.Report(Id,
                KsIntegrityFindingCode.UserDataSemanticsDiffer,
                KsIntegritySeverity.Definitive,
                "open-missing-returned:" + streamTypeName);
            DeleteQuietly(context, path);
        }
        catch (FileNotFoundException exception)
        {
            // What the engine does. The exception is still worth a look: it should come from the runtime.
            context.CheckException(exception);
        }
        catch (Exception exception)
        {
            ReportUnexpected(context, "open-missing", exception);
        }
    }
}

/// <summary>
///     G3. Creates a file over an existing one. The engine's is emptied first. The replacement reuses the
///         existing buffer, so the old length survives.
/// </summary>
internal sealed class KsIntegrityUserDataTruncateProbe : KsIntegrityUserDataProbe
{
    private const int FirstLength = 4;
    private const int SecondLength = 1;

    public override KsIntegrityProbeId Id => KsIntegrityProbeId.UserDataTruncateOnCreate;

    protected override void RunOnDisk(KsIntegrityProbeContext context)
    {
        var path = ScratchPath(context, ".tmp");

        try
        {
            WriteBytes(context, path, FirstLength);
            WriteBytes(context, path, SecondLength);

            long length;
            using (var stream = context.Surface.UserDataOpen(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                length = stream.Length;
            }

            if (length != SecondLength)
            {
                context.Report(Id,
                    KsIntegrityFindingCode.UserDataSemanticsDiffer,
                    KsIntegritySeverity.Definitive,
                    "create-kept-length:" + length.ToString(CultureInfo.InvariantCulture));
            }
        }
        catch (Exception exception)
        {
            ReportUnexpected(context, "truncate", exception);
        }
        finally
        {
            DeleteQuietly(context, path);
        }
    }
}

/// <summary>
///     G4. Writes a file two directories deep. The engine succeeds. The replacement's path lookup does not
///         descend past the first segment, so it cannot find the file's parent.
/// </summary>
internal sealed class KsIntegrityUserDataNestedProbe : KsIntegrityUserDataProbe
{
    public override KsIntegrityProbeId Id => KsIntegrityProbeId.UserDataNestedFile;

    protected override void RunOnDisk(KsIntegrityProbeContext context)
    {
        var outer = ScratchPath(context, string.Empty);
        var inner = outer / "inner";

        try
        {
            context.Surface.UserDataCreateDirectory(outer);
            context.Surface.UserDataCreateDirectory(inner);
            WriteBytes(context, inner / "entry.tmp", 1);
        }
        catch (Exception exception)
        {
            if (exception.GetType().FullName == KsIntegrityBaseline.DirectoryNotFoundTypeName)
            {
                // Both directories were created a moment ago, by calls that returned.
                context.Report(Id,
                    KsIntegrityFindingCode.UserDataSemanticsDiffer,
                    KsIntegritySeverity.Definitive,
                    "nested-write-threw:" + exception.GetType().FullName);
                context.CheckException(exception);
            }
            else
            {
                ReportUnexpected(context, "nested-write", exception);
            }
        }
        finally
        {
            DeleteQuietly(context, outer);
        }
    }
}

/// <summary>
///     G5. Opens a file written a moment ago and looks at the stream's type. The engine returns the runtime's
///         file stream. The replacement returns its own stream class.
/// </summary>
internal sealed class KsIntegrityUserDataStreamTypeProbe : KsIntegrityUserDataProbe
{
    public override KsIntegrityProbeId Id => KsIntegrityProbeId.UserDataStreamType;

    public override KsIntegrityCadence Cadence => KsIntegrityCadence.Startup | KsIntegrityCadence.Occasional;

    protected override void RunOnDisk(KsIntegrityProbeContext context)
    {
        var path = ScratchPath(context, ".tmp");

        try
        {
            WriteBytes(context, path, 1);

            Type streamType;
            using (var stream = context.Surface.UserDataOpen(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                streamType = stream.GetType();
            }

            if (streamType.FullName != KsIntegrityBaseline.UserDataStreamTypeName)
            {
                context.Report(Id,
                    KsIntegrityFindingCode.ResultTypeUnexpected,
                    KsIntegritySeverity.Definitive,
                    streamType.FullName);
            }

            context.CheckType(Id, streamType, "stream:");
        }
        catch (Exception exception)
        {
            ReportUnexpected(context, "stream-type", exception);
        }
        finally
        {
            DeleteQuietly(context, path);
        }
    }
}
