using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Tools.Components;
using Content.Shared.Tools.Systems;
using Content.Shared.Verbs;
using Robust.Shared.Audio.Systems;

namespace Content.Shared._KS14.Klovnmed.WoundTending;

/// <summary>
///     Tends wounds on a <see cref="KsWoundTendingComponent"/> while it's enabled. Predicted: everything it reads is
///         networked, and construction, which the client can't see, only switches <see cref="KsWoundTendingComponent.Enabled"/>.
/// </summary>
/// <remarks>
///     Using a tool made for it (<see cref="KsWoundTendingEntry.Quality"/>) on the patient tends. A tool that only stands
///         in for one (<see cref="KsWoundTendingEntry.Substitutes"/>) tends through the verb instead, so that using it
///         on the patient stays with what it's made for: wirecutters on an open incision still amputate. No surgery
///         step takes a tending quality, so a click never has two meanings.
/// </remarks>
public sealed partial class KsWoundTendingSystem : EntitySystem
{
    [Dependency] private SharedToolSystem _toolSystem = default!;
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;

    [Dependency] private EntityQuery<DamageableComponent> _damageableQuery = default!;
    [Dependency] private EntityQuery<ToolComponent> _toolQuery = default!;

    /// <summary>
    ///     Enables tending while <paramref name="node"/>, the entity's construction node, is one of
    ///         <see cref="KsWoundTendingComponent.Nodes"/>. Called by the server, which runs construction.
    /// </summary>
    public void SetNode(Entity<KsWoundTendingComponent?> entity, string? node)
    {
        if (!Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            return;

        var enabled = node != null && entity.Comp.Nodes.Contains(node);
        if (entity.Comp.Enabled == enabled)
            return;

        entity.Comp.Enabled = enabled;
        Dirty(entity);
    }

    /// <summary>
    ///     The first entry the tool can tend now, and how many times longer it takes with this tool.
    /// </summary>
    /// <param name="allowSubstitutes">Whether a quality that only stands in for the entry's own will do.</param>
    public bool CanTend(Entity<KsWoundTendingComponent> entity, EntityUid toolUid, bool allowSubstitutes, out int entryIndex, out float delayMultiplier)
    {
        for (entryIndex = 0; entryIndex < entity.Comp.Entries.Count; entryIndex++)
        {
            if (CanTendEntry(entity, toolUid, entryIndex, allowSubstitutes, out delayMultiplier))
                return true;
        }

        entryIndex = -1;
        delayMultiplier = 1f;
        return false;
    }

    /// <summary>
    ///     Whether the tool can tend this entry now.
    /// </summary>
    public bool CanTendEntry(Entity<KsWoundTendingComponent> entity, EntityUid toolUid, int entryIndex, bool allowSubstitutes, out float delayMultiplier)
    {
        delayMultiplier = 1f;
        if (!entity.Comp.Enabled ||
            entryIndex < 0 ||
            entryIndex >= entity.Comp.Entries.Count ||
            !_damageableQuery.TryComp(entity.Owner, out var damageableComponent))
            return false;

        var entry = entity.Comp.Entries[entryIndex];
        return TryGetDelayMultiplier(entry, toolUid, allowSubstitutes, out delayMultiplier) &&
               GetTendableDamage((entity.Owner, damageableComponent), entry).GetTotal() > entry.Threshold;
    }

    private bool TryGetDelayMultiplier(KsWoundTendingEntry entry, EntityUid toolUid, bool allowSubstitutes, out float delayMultiplier)
    {
        delayMultiplier = 1f;
        if (_toolSystem.HasQuality(toolUid, entry.Quality))
            return true;

        if (!allowSubstitutes)
            return false;

        var found = false;
        foreach (var (quality, multiplier) in entry.Substitutes)
        {
            if (!_toolSystem.HasQuality(toolUid, quality) ||
                found && multiplier >= delayMultiplier)
                continue;

            delayMultiplier = multiplier;
            found = true;
        }

        return found;
    }

    /// <summary>
    ///     Whether the tool has a quality made for tending anything here, such as a hemostat.
    /// </summary>
    private bool IsTendingTool(Entity<KsWoundTendingComponent> entity, EntityUid toolUid)
    {
        foreach (var entry in entity.Comp.Entries)
        {
            if (_toolSystem.HasQuality(toolUid, entry.Quality))
                return true;
        }

        return false;
    }

    private DamageSpecifier GetTendableDamage(Entity<DamageableComponent> entity, KsWoundTendingEntry entry)
    {
        var damage = _damageableSystem.GetPositiveDamage(entity, entry.Group);
        if (entry.Types is not { } types)
            return damage;

        var tendable = new DamageSpecifier();
        foreach (var (type, value) in damage.DamageDict)
        {
            if (types.Contains(type))
                tendable.DamageDict.Add(type, value);
        }

        return tendable;
    }

    /// <summary>
    ///     Heals up to the entry's amount of what it tends, spread by weight over the types that are damaged.
    /// </summary>
    /// <returns>Whether it healed anything.</returns>
    private bool Tend(Entity<DamageableComponent> entity, KsWoundTendingEntry entry, EntityUid userUid)
    {
        var damage = GetTendableDamage(entity, entry);
        var total = damage.GetTotal();
        if (total <= FixedPoint2.Zero)
            return false;

        if (total > entry.Amount)
            damage *= entry.Amount / total;

        _damageableSystem.ChangeDamage(entity.AsNullable(), -damage, ignoreResistances: true, interruptsDoAfters: false, origin: userUid);
        return GetTendableDamage(entity, entry).GetTotal() < total;
    }

    private bool TryStartTending(Entity<KsWoundTendingComponent> entity, EntityUid userUid, EntityUid toolUid, bool allowSubstitutes)
    {
        if (!_toolQuery.TryComp(toolUid, out var toolComponent) ||
            !CanTend(entity, toolUid, allowSubstitutes, out var entryIndex, out var delayMultiplier))
            return false;

        var doAfterArgs = new DoAfterArgs(EntityManager,
            userUid,
            entity.Comp.Delay * delayMultiplier / toolComponent.SpeedModifier,
            new KsWoundTendingDoAfterEvent(entryIndex, allowSubstitutes),
            entity.Owner,
            target: entity.Owner,
            used: toolUid)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
            AttemptFrequency = AttemptFrequency.EveryTick,
        };

        if (!_doAfterSystem.TryStartDoAfter(doAfterArgs))
            return false;

        _audioSystem.PlayPredicted(toolComponent.UseSound, entity.Owner, userUid);
        return true;
    }

    [SubscribeLocalEvent]
    private void OnInteractUsing(Entity<KsWoundTendingComponent> entity, ref InteractUsingEvent args)
    {
        if (args.Handled ||
            !entity.Comp.Enabled ||
            !IsTendingTool(entity, args.Used))
            return;

        if (!CanTend(entity, args.Used, allowSubstitutes: false, out _, out _))
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-wound-tending-nothing-to-tend"), entity.Owner, args.User);
            return;
        }

        args.Handled = TryStartTending(entity, args.User, args.Used, allowSubstitutes: false);
    }

    [SubscribeLocalEvent]
    private void OnGetInteractionVerbs(Entity<KsWoundTendingComponent> entity, ref GetVerbsEvent<InteractionVerb> args)
    {
        if (!args.CanAccess ||
            !args.CanInteract ||
            args.Using is not { } toolUid ||
            !CanTend(entity, toolUid, allowSubstitutes: true, out _, out _))
            return;

        var userUid = args.User;
        // An interaction verb, not a utility one: utility verbs are raised on the held tool, not the patient.
        args.Verbs.Add(new InteractionVerb
        {
            Act = () => TryStartTending(entity, userUid, toolUid, allowSubstitutes: true),
            IconEntity = GetNetEntity(toolUid),
            Text = Loc.GetString("ks-wound-tending-verb"),
            Message = Loc.GetString("ks-wound-tending-verb-message"),
        });
    }

    [SubscribeLocalEvent]
    private void OnDoAfterAttempt(Entity<KsWoundTendingComponent> entity, ref DoAfterAttemptEvent<KsWoundTendingDoAfterEvent> args)
    {
        if (args.Event.Used is not { } toolUid ||
            !CanTendEntry(entity, toolUid, args.Event.Entry, args.Event.AllowSubstitutes, out _))
            args.Cancel();
    }

    [SubscribeLocalEvent]
    private void OnDoAfter(Entity<KsWoundTendingComponent> entity, ref KsWoundTendingDoAfterEvent args)
    {
        // Checked again here, not only as it started: the incision may have been closed, or the tool switched to
        // another mode, since.
        if (args.Cancelled ||
            args.Handled ||
            args.Used is not { } toolUid ||
            !CanTendEntry(entity, toolUid, args.Entry, args.AllowSubstitutes, out var delayMultiplier) ||
            !_damageableQuery.TryComp(entity.Owner, out var damageableComponent))
            return;

        args.Handled = true;

        // Something can stop healing (no Injurable, a veto on BeforeDamageChangedEvent): don't go round forever.
        if (!Tend((entity.Owner, damageableComponent), entity.Comp.Entries[args.Entry], args.User))
            return;

        // Keep going while there's anything left this tool can tend at the same speed: a repeat keeps its delay.
        if (!CanTend(entity, toolUid, args.AllowSubstitutes, out var next, out var nextDelayMultiplier) ||
            !MathHelper.CloseTo(nextDelayMultiplier, delayMultiplier))
            return;

        args.Entry = next;
        args.Repeat = true;

        if (_toolQuery.TryComp(toolUid, out var toolComponent))
            _audioSystem.PlayPredicted(toolComponent.UseSound, entity.Owner, args.User);
    }
}
