using Content.Server.Power.Components;

namespace Content.Server.Power.EntitySystems;

public sealed partial class ApcSystem
{
    /// <summary>
    ///     Puts the APC's main breaker to <paramref name="enabled"/>, as a hand on it would; nothing if it is there
    ///         already. True if the breaker moved.
    /// </summary>
    public bool SetMainBreaker(EntityUid uid, bool enabled, ApcComponent? apc = null)
    {
        if (!Resolve(uid, ref apc, logMissing: false) || apc.MainBreakerEnabled == enabled)
            return false;

        ApcToggleBreaker(uid, apc);
        return true;
    }
}
