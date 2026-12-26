using Robust.Shared.Timing;

namespace Content.Shared._KS14.Klovnmed.OrganDamage;

/// <summary>
///     Keeps the damage done to single organs, see <see cref="KsOrganDamageComponent"/>.
/// </summary>
public sealed partial class KsOrganDamageSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;

    [Dependency] private EntityQuery<KsOrganDamageComponent> _organDamageQuery = default!;

    /// <returns>The damage the organ has now; 0 if it was never damaged.</returns>
    public float GetDamage(Entity<KsOrganDamageComponent?> organ)
    {
        if (!_organDamageQuery.Resolve(organ.Owner, ref organ.Comp, logMissing: false))
            return 0f;

        var elapsedSeconds = (float)(_gameTiming.CurTime - organ.Comp.LastUpdate).TotalSeconds;
        return MathF.Max(0f, organ.Comp.LastDamage - organ.Comp.RecoveryPerSecond * elapsedSeconds);
    }

    /// <returns>The damage the organ has after adding to it.</returns>
    public float AddDamage(EntityUid organUid, float amount)
    {
        var damage = GetDamage(organUid);
        if (amount <= 0f)
            return damage;

        var organDamageComponent = EnsureComp<KsOrganDamageComponent>(organUid);
        organDamageComponent.LastDamage = damage + amount;
        organDamageComponent.LastUpdate = _gameTiming.CurTime;
        Dirty(organUid, organDamageComponent);

        return organDamageComponent.LastDamage;
    }

    /// <summary>
    ///     Makes the organ as good as new.
    /// </summary>
    public void ClearDamage(EntityUid organUid)
    {
        RemComp<KsOrganDamageComponent>(organUid);
    }
}
