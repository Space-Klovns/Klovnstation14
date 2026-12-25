using Content.Shared._KS14.Projectiles;
using Content.Shared.Damage.Components;
using Robust.Shared.Timing;

namespace Content.Shared.Damage.Systems;

public sealed partial class RequireProjectileTargetSystem
{
    [Dependency] private IGameTiming _ksGameTiming = default!;
    [Dependency] private EntityQuery<RequireProjectileTargetComponent> _ksRequireTargetQuery = default!;

    /// <summary>
    ///     Whether a shot has to be aimed at <paramref name="entity"/> to hit it, for a shooter who sees everything
    ///         <paramref name="lag"/> late. Someone who went down within that time was still standing on their screen, and
    ///         the shot they saw hit flew over on the server, into the wall behind.
    /// </summary>
    /// <remarks>
    ///     Only going down is seen late here. Getting up is not: a client may predict it (a knockdown running out), so
    ///         whoever is up now may have been up for the shooter too, and is hit as they always were.
    /// </remarks>
    /// <param name="lag">How far behind the shooter saw it, as the server measures it: never what a client says.</param>
    public bool KsRequiresTarget(Entity<RequireProjectileTargetComponent?> entity, TimeSpan lag)
    {
        if (!_ksRequireTargetQuery.Resolve(ref entity, logMissing: false) || !entity.Comp!.Active)
            return false;

        return lag <= TimeSpan.Zero || _ksGameTiming.CurTime - entity.Comp.KsActiveSince >= lag;
    }

    private TimeSpan KsGetShotLag(EntityUid projectileUid)
    {
        var ev = new KsGetShotLagEvent();
        RaiseLocalEvent(projectileUid, ref ev);
        return ev.Lag;
    }
}
