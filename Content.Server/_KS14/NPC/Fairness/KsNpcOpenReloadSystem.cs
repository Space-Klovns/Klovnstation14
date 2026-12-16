using Content.Shared._KS14.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     Reloading in the open: the moment an NPC with <see cref="KsNpcMistakesSettings"/> fires its gun dry, it rolls
///         <see cref="KsNpcMistakesSettings.OpenReloadChance"/> once, and the result stands for
///         <see cref="KsNpcMistakesSettings.OpenReloadRollCooldown"/> (a magazine run dry again within it is not rolled for).
///         An HTN that asks (<c>OpenReloadDuePrecondition</c>) then reloads where it stands instead of from cover. The roll is
///         made here, on the shot, so that planning only reads it: a plan rolled for on every replan would come up within
///         a second or two.
/// </summary>
public sealed partial class KsNpcOpenReloadSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IRobustRandom _robustRandom = default!;

    [Dependency] private EntityQuery<KsNpcFairnessComponent> _fairnessQuery = default!;

    [SubscribeLocalEvent]
    private void OnKsShooterFiredGun(Entity<KsNpcFairnessComponent> entity, ref KsShooterFiredGunEvent args)
    {
        if (entity.Comp.Mistakes == null)
            return;

        var ammoEv = new GetAmmoCountEvent();
        RaiseLocalEvent(args.Gun.Owner, ref ammoEv);

        if (ammoEv.Count > 0)
            return;

        NoteRanDry(entity);
    }

    /// <summary>
    ///     <paramref name="entity"/>'s gun has just run dry: rolls whether it reloads in the open, unless the last roll still
    ///         stands.
    /// </summary>
    public void NoteRanDry(Entity<KsNpcFairnessComponent> entity)
    {
        if (entity.Comp.Mistakes is not { } settings)
            return;

        var now = _gameTiming.CurTime;
        if (entity.Comp.OpenReloadRolledAt is { } rolledAt && now < rolledAt + settings.OpenReloadRollCooldown)
            return;

        entity.Comp.OpenReloadRolledAt = now;
        entity.Comp.OpenReload = _robustRandom.Prob(settings.OpenReloadChance);
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> reloads where it stands: it rolled to when its gun last ran dry, and that roll still
    ///         stands. False for an NPC without the settings. Pure.
    /// </summary>
    public bool IsOpenReloadDue(EntityUid uid)
    {
        return _fairnessQuery.TryComp(uid, out var fairnessComponent) &&
               fairnessComponent.Mistakes is { } settings &&
               fairnessComponent.OpenReload &&
               fairnessComponent.OpenReloadRolledAt is { } rolledAt &&
               _gameTiming.CurTime < rolledAt + settings.OpenReloadRollCooldown;
    }
}
