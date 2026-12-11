using Content.Server.Power.Components;

namespace Content.Server.Power.EntitySystems;

public sealed partial class ApcSystem
{
    /// <summary>
    ///     Puts the APC's main breaker to <paramref name="enabled"/>, as a hand on it would; nothing if it is there
    ///         already. True if the breaker moved.
    /// </summary>
    public bool SetMainBreaker(Entity<ApcComponent?> entity, bool enabled)
    {
        if (!Resolve(entity.Owner, ref entity.Comp, logMissing: false) || entity.Comp.MainBreakerEnabled == enabled)
            return false;

        ApcToggleBreaker(entity.Owner, entity.Comp);
        return true;
    }
}
