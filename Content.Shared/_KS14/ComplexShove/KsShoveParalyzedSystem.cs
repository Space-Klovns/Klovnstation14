using System.Linq;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Standing;
using Content.Shared.Stunnable;

namespace Content.Shared._KS14.ComplexShove;

/// <summary>
///     What a shove or a slam may do to someone on the floor, once each until they stand up: paralyze them, then make them
///         drop what they hold (<see cref="KsShoveParalyzedComponent"/>).
/// </summary>
public sealed partial class KsShoveParalyzedSystem : EntitySystem
{
    [Dependency] private SharedHandsSystem _handsSystem = default!;
    [Dependency] private SharedStunSystem _stunSystem = default!;

    [Dependency] private EntityQuery<KsShoveParalyzedComponent> _paralyzedQuery = default!;

    /// <summary>
    ///     Whether <paramref name="target"/> has had their paralysis for this time on the floor.
    /// </summary>
    public bool IsParalyzed(EntityUid target)
    {
        return _paralyzedQuery.HasComp(target);
    }

    /// <summary>
    ///     Whether <paramref name="target"/> has had their disarm, too.
    /// </summary>
    public bool IsDisarmed(EntityUid target)
    {
        return _paralyzedQuery.TryComp(target, out var paralyzedComponent) && paralyzedComponent.Disarmed;
    }

    /// <summary>
    ///     Kicks someone lying down onto their side, paralyzing them for <paramref name="time"/>.
    /// </summary>
    /// <returns>Whether it did: not if they are stunned already.</returns>
    public bool TryKickOver(EntityUid target, TimeSpan time)
    {
        // Stunned by something else: a kick wouldn't add anything, and mustn't extend it.
        return !HasComp<StunnedComponent>(target) && ParalyzeBriefly(target, time, drop: false);
    }

    /// <summary>
    ///     Paralyzes <paramref name="target"/>, already knocked down, for <paramref name="time"/>, leaving the
    ///         knockdown to run on after it. It counts as the kick while down: the next shove against a wall makes them
    ///         drop what they hold, and none paralyzes them again until they have stood up.
    /// </summary>
    /// <param name="drop">Whether they drop what they hold now.</param>
    /// <returns>Whether it took.</returns>
    public bool ParalyzeBriefly(EntityUid target, TimeSpan time, bool drop)
    {
        if (!_stunSystem.TryUpdateParalyzeDuration(target, time, drop))
            return false;

        EnsureComp<KsShoveParalyzedComponent>(target);
        return true;
    }

    /// <summary>
    ///     Makes someone paralyzed so drop everything they hold.
    /// </summary>
    public void Disarm(Entity<KsShoveParalyzedComponent?> target)
    {
        if (!_paralyzedQuery.Resolve(target.Owner, ref target.Comp))
            return;

        target.Comp.Disarmed = true;
        Dirty(target);

        foreach (var hand in _handsSystem.EnumerateHands(target.Owner).ToList())
        {
            // Grabs and carries live in hands as virtual items: dropping those isn't a disarm.
            if (_handsSystem.TryGetHeldItem(target.Owner, hand, out var held) && !HasComp<VirtualItemComponent>(held))
                _handsSystem.TryDrop(target.Owner, hand, checkActionBlocker: false);
        }
    }

    // StoodEvent is a by-value class event, which has no Entity<T> handler form.
    [SubscribeLocalEvent]
    private void OnStood(EntityUid uid, KsShoveParalyzedComponent component, StoodEvent args)
    {
        RemCompDeferred<KsShoveParalyzedComponent>(uid);
    }
}
