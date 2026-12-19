namespace Content.Shared.SSDIndicator;

public sealed partial class SSDIndicatorSystem
{
    /// <summary>
    ///     Marks an NPC-driven mob as not SSD. <see cref="SSDIndicatorComponent.IsSSD"/> starts true for anything no player
    ///         is attached to, so with <c>ic.ssd_sleep</c> on, every NPC fell asleep (knocked down) after the SSD time, and
    ///         went on being re-slept. A player taking the body over and leaving makes it SSD again as usual.
    /// </summary>
    public void KsMarkNpcNotSsd(Entity<SSDIndicatorComponent?> entity)
    {
        if (!Resolve(entity, ref entity.Comp, logMissing: false) || !entity.Comp.IsSSD)
            return;

        entity.Comp.IsSSD = false;
        entity.Comp.FallAsleepTime = TimeSpan.Zero;
        _statusEffects.TryRemoveStatusEffect(entity, StatusEffectSSDSleeping);
        Dirty(entity.Owner, entity.Comp);
    }
}
