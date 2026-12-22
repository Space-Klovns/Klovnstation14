using Content.Shared._KS14.Flood.Forms;
using Content.Shared.Actions;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Mobs.Systems;

namespace Content.Shared._KS14.Flood.Infection;

/// <summary>
/// Keeps infectors on their hosts, and takes the actions that shake them off or reanimate the fallen.
/// </summary>
public abstract partial class KsSharedFloodInfectorSystem : EntitySystem
{
    [Dependency] protected MobStateSystem MobStateSystem = default!;
    [Dependency] protected SharedActionsSystem ActionsSystem = default!;
    [Dependency] protected SharedBuckleSystem BuckleSystem = default!;
    [Dependency] protected EntityQuery<BuckleComponent> BuckleQuery = default!;
    [Dependency] protected EntityQuery<KsFloodHostComponent> HostQuery = default!;
    [Dependency] protected EntityQuery<StrapComponent> StrapQuery = default!;
    [Dependency] private KsSharedFloodFormSystem _formSystem = default!;

    [SubscribeLocalEvent]
    private void OnHostStrapAttempt(Entity<KsFloodHostComponent> entity, ref StrapAttemptEvent args)
    {
        if (args.Buckle.Owner != entity.Comp.Infector)
            args.Cancelled = true;
    }

    // The melee HTN's first task when buckled is to unbuckle itself. A latched infector must stay attached until
    // resistance, death or cleanup.
    [SubscribeLocalEvent]
    private void OnHostUnstrapAttempt(Entity<KsFloodHostComponent> entity, ref UnstrapAttemptEvent args)
    {
        if (args.Buckle.Owner == entity.Comp.Infector)
            args.Cancelled = true;
    }

    // By-value class events cannot use Entity<T> handlers (RA0054).
    [SubscribeLocalEvent]
    private void OnResistAction(EntityUid uid, KsFloodHostComponent component, KsFloodResistActionEvent args)
    {
        if (args.Handled || args.Performer != uid || !MobStateSystem.IsAlive(uid) ||
            !StrapQuery.HasComp(uid) || !IsLatchedTo(component.Infector, uid))
            return;

        // Unbuckle already predicts movement and audio for the user. The server's UnbuckledEvent handler clears the
        // infection and its action.
        args.Handled = true;
        BuckleSystem.Unbuckle(component.Infector, uid);
    }

    [SubscribeLocalEvent]
    private void OnReanimateAction(EntityUid uid, KsFloodInfectorComponent component, KsFloodReanimateActionEvent args)
    {
        if (args.Handled || args.Performer != uid || !_formSystem.IsActive(uid) || BuckleSystem.IsBuckled(uid))
            return;

        args.Handled = TryReanimate((uid, component));
    }

    /// <summary>
    /// Spends the infector to revive a fallen combat form in range. The client only predicts the cooldown.
    /// </summary>
    protected abstract bool TryReanimate(Entity<KsFloodInfectorComponent> entity);

    /// <summary>
    /// Whether the infector is physically attached to the host.
    /// </summary>
    protected bool IsLatchedTo(EntityUid infectorUid, EntityUid hostUid)
        => BuckleQuery.TryComp(infectorUid, out var buckleComponent) && buckleComponent.BuckledTo == hostUid;
}
