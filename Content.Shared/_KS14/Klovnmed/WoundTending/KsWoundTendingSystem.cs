using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Interaction;
using Content.Shared.Tools.Systems;

namespace Content.Shared._KS14.Klovnmed.WoundTending;

public sealed partial class KsWoundTendingSystem : EntitySystem
{
    [Dependency] private SharedToolSystem _toolSystem = default!;
    [Dependency] private DamageableSystem _damageableSystem = default!;

    [Dependency] private EntityQuery<DamageableComponent> _damageableQuery = default!;

    public void SetEnabled(Entity<KsWoundTendingComponent?> entity, bool enabled)
    {
        if (!Resolve(entity.Owner, ref entity.Comp, logMissing: false) ||
            entity.Comp.Enabled == enabled)
            return;

        entity.Comp.Enabled = enabled;
        Dirty(entity);
    }

    /// <summary>
    ///     The first entry the tool can tend that has damage to tend, if any.
    /// </summary>
    private int? PickEntry(Entity<KsWoundTendingComponent> entity, EntityUid toolUid)
    {
        if (!entity.Comp.Enabled ||
            !_damageableQuery.TryComp(entity.Owner, out var damageableComponent))
            return null;

        for (var i = 0; i < entity.Comp.Entries.Count; i++)
        {
            var entry = entity.Comp.Entries[i];
            if (!_toolSystem.HasQuality(toolUid, entry.Quality))
                continue;

            if (_damageableSystem.GetPositiveDamage((entity.Owner, damageableComponent), entry.Group).GetTotal() > entry.Threshold)
                return i;
        }

        return null;
    }

    [SubscribeLocalEvent]
    private void OnInteractUsing(Entity<KsWoundTendingComponent> entity, ref InteractUsingEvent args)
    {
        if (args.Handled ||
            PickEntry(entity, args.Used) is not { } index)
            return;

        args.Handled = _toolSystem.UseTool(
            args.Used,
            args.User,
            entity.Owner,
            entity.Comp.Delay,
            new[] { entity.Comp.Entries[index].Quality },
            new KsWoundTendingDoAfterEvent(index),
            out _,
            ksPredicted: true);
    }

    [SubscribeLocalEvent]
    private void OnDoAfter(Entity<KsWoundTendingComponent> entity, ref KsWoundTendingDoAfterEvent args)
    {
        if (args.Cancelled ||
            args.Handled ||
            args.Used is not { } toolUid ||
            args.Entry < 0 ||
            args.Entry >= entity.Comp.Entries.Count)
            return;

        args.Handled = true;

        var entry = entity.Comp.Entries[args.Entry];
        _damageableSystem.HealDistributed(entity.Owner, -entry.Amount, entry.Group, args.User);

        // Keep going while there's anything left this tool can tend.
        if (PickEntry(entity, toolUid) is not { } next)
            return;

        args.Entry = next;
        args.Repeat = true;
    }
}
