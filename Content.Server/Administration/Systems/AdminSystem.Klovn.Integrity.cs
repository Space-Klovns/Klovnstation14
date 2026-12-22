using Content.Server._KS14.Integrity;

namespace Content.Server.Administration.Systems;

public sealed partial class AdminSystem
{
    [Dependency] private IKsIntegrityPolicy _ksIntegrityPolicy = default!;

    // The policy outlives this system, so it is let go of in Shutdown.
    private void KsInitializeIntegrity()
    {
        _ksIntegrityPolicy.StatusChanged += UpdatePlayerList;
    }

    private void KsShutdownIntegrity()
    {
        _ksIntegrityPolicy.StatusChanged -= UpdatePlayerList;
    }
}
