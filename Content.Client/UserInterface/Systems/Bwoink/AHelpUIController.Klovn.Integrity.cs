using Content.Client._KS14.Integrity;

namespace Content.Client.UserInterface.Systems.Bwoink;

public sealed partial class AHelpUIController
{
    /// <summary>
    ///     Passed as the sender of the call the integrity canary makes, so that the handler knows to stop after
    ///         counting it. Never changes, so one for every client in the process is fine.
    /// </summary>
    private static readonly object KsIntegritySentinel = new();

    [Dependency] private KsIntegrityManager _ksIntegrityManager = default!;

    /// <summary>
    ///     Counts a call of <see cref="ReceivedBwoink"/>. The reference cheat launcher skips that method outright
    ///         so that admin messages raise no window or sound; a skipped method never gets here.
    /// </summary>
    /// <returns>True if the call was the canary's own, and the handler should do nothing more.</returns>
    private bool KsIntegrityCountReceivedBwoink(object? sender)
    {
        _ksIntegrityManager.Touch(KsIntegrityCanary.ReceivedBwoink);
        return ReferenceEquals(sender, KsIntegritySentinel);
    }

    /// <summary>
    ///     Calls <see cref="ReceivedBwoink"/> the way that makes it return right after counting the call.
    /// </summary>
    internal void KsIntegrityCallReceivedBwoink()
    {
        ReceivedBwoink(KsIntegritySentinel, null!);
    }
}
