using System.IO;
using Content.Shared._KS14.Integrity;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Integrity.Probes;

// F. Behavioural canaries.
//
// These do not look for a patch. They use the patched feature and check that it still works. F1, the command
// echo, is not a probe class: the manager sends the command beside each report, and the server judges.

/// <summary>
///     F2. A content method that a patch skips never runs its first line. That line counts the call; this calls
///         the method and looks at the count.
/// </summary>
internal sealed class KsIntegritySelfCallCanaryProbe : KsIntegrityProbe
{
    private static readonly KsIntegrityCanary[] Canaries =
    {
        KsIntegrityCanary.ReceivedBwoink,
    };

    public override KsIntegrityProbeId Id => KsIntegrityProbeId.SelfCallCanary;

    public override KsIntegrityCadence Cadence => KsIntegrityCadence.Startup | KsIntegrityCadence.Occasional;

    protected override void Run(KsIntegrityProbeContext context)
    {
        foreach (var canary in Canaries)
        {
            var before = context.Canaries.Count(canary);

            bool called;
            try
            {
                called = context.Surface.TryCallCanary(canary);
            }
            catch (Exception exception)
            {
                context.CheckException(exception);
                called = false;
            }

            if (!called)
            {
                context.Report(Id, KsIntegrityFindingCode.CanaryUnavailable, KsIntegritySeverity.Info, canary.ToString());
                continue;
            }

            if (context.Canaries.Count(canary) != before)
                continue;

            context.Report(Id, KsIntegrityFindingCode.CanaryNotTouched, KsIntegritySeverity.Definitive, canary.ToString());
        }
    }
}

/// <summary>
///     F3. Reads the persistence token the server issued in an earlier session, and stores a new one if the
///         server sent one. Under the reference launcher's user data virtualisation nothing written reaches the
///         disk, so last session's token is never there. A missing token alone means a fresh install: the
///         server, which knows whether this account was issued one, does the comparing.
/// </summary>
internal sealed class KsIntegrityPersistenceTokenProbe : KsIntegrityProbe
{
    /// <summary>
    ///     At the root of user data, under a name that says nothing.
    /// </summary>
    private static readonly ResPath TokenPath = new("/ks_session.bin");

    public override KsIntegrityProbeId Id => KsIntegrityProbeId.PersistenceToken;

    // Only when asked: the token belongs to the server's challenge.
    public override KsIntegrityCadence Cadence => KsIntegrityCadence.None;

    protected override void Run(KsIntegrityProbeContext context)
    {
        var surface = context.Surface;

        try
        {
            if (surface.UserDataExists(TokenPath))
            {
                using var stream = surface.UserDataOpen(TokenPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                var token = new byte[KsIntegrityProtocol.TokenBytes];
                var read = 0;
                while (read < token.Length)
                {
                    var chunk = stream.Read(token, read, token.Length - read);
                    if (chunk <= 0)
                        break;

                    read += chunk;
                }

                context.StoredToken = read == token.Length ? token : Array.Empty<byte>();
            }
            else
            {
                context.StoredToken = Array.Empty<byte>();
            }
        }
        catch (Exception exception)
        {
            context.StoredToken = Array.Empty<byte>();
            context.Report(Id, KsIntegrityFindingCode.TokenUnavailable, KsIntegritySeverity.Info, "read:" + exception.GetType().FullName);
            context.CheckException(exception);
        }

        var tokenToStore = context.TokenToStore;
        context.TokenToStore = Array.Empty<byte>();
        if (tokenToStore.Length != KsIntegrityProtocol.TokenBytes)
            return;

        try
        {
            using var stream = surface.UserDataOpen(TokenPath, FileMode.Create, FileAccess.Write, FileShare.None);
            stream.Write(tokenToStore, 0, tokenToStore.Length);
        }
        catch (Exception exception)
        {
            context.Report(Id, KsIntegrityFindingCode.TokenUnavailable, KsIntegritySeverity.Info, "write:" + exception.GetType().FullName);
            context.CheckException(exception);
        }
    }
}
