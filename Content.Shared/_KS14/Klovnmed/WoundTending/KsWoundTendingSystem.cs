using Content.Shared._KS14.Construction;
using Content.Shared._KS14.ConstructionEdgeDialogue;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Construction.Steps;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Tools;
using Content.Shared.Tools.Components;
using Content.Shared.Tools.Systems;
using Content.Shared.Verbs;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Klovnmed.WoundTending;

/// <summary>
///     Tends wounds on a <see cref="KsWoundTendingComponent"/> while it's enabled. Predicted: everything it reads is
///         networked, and construction, which the client can't see, only switches <see cref="KsWoundTendingComponent.Enabled"/>.
/// </summary>
/// <remarks>
///     Using a tool made for it (<see cref="KsWoundTendingEntry.Quality"/>) on the patient tends. A tool that only stands
///         in for one (<see cref="KsWoundTendingEntry.Substitutes"/>) tends through the verb instead, so that using it
///         on the patient stays with what it's made for: wirecutters on an open incision still amputate. No surgery
///         step takes a tending quality, so a click never has two meanings. The surgery menu also offers tending each
///         kind of wound there is: picked, it is chosen as a surgery step is, and examining the patient shows the tool
///         it takes. Then any tool that tends it, a stand-in too, tends it when used on the patient.
/// </remarks>
public sealed partial class KsWoundTendingSystem : EntitySystem
{
    [Dependency] private SharedToolSystem _toolSystem = default!;
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedHandsSystem _handsSystem = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;

    [Dependency] private EntityQuery<DamageableComponent> _damageableQuery = default!;
    [Dependency] private EntityQuery<ToolComponent> _toolQuery = default!;

    /// <summary>
    ///     Prefix of a surgery menu option's id that tends an entry, by index.
    /// </summary>
    private const string MenuPrefix = "tend:";

    /// <summary>
    ///     Enables tending while the entity's construction node is one of <see cref="KsWoundTendingComponent.Nodes"/>.
    ///         Raised on the server, which runs construction; this is how the client learns that the wound is open,
    ///         and can predict tending it.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnNodeChanged(Entity<KsWoundTendingComponent> entity, ref KsConstructionNodeChangedEvent args)
    {
        var enabled = args.NewNode is { } node && entity.Comp.Nodes.Contains(node.Name);
        if (entity.Comp.Enabled == enabled)
            return;

        entity.Comp.Enabled = enabled;
        if (!enabled)
            entity.Comp.SelectedEntry = null;

        Dirty(entity);
    }

    /// <summary>
    ///     The first entry the tool can tend now, and how many times longer it takes with this tool. A quality that
    ///         only stands in for the entry's own will do.
    /// </summary>
    public bool TryGetStep(Entity<KsWoundTendingComponent> entity, EntityUid toolUid, out KsWoundTendingStep step)
    {
        step = default;
        if (!entity.Comp.Enabled ||
            !_damageableQuery.TryComp(entity.Owner, out var damageableComponent))
            return false;

        for (var entryIndex = 0; entryIndex < entity.Comp.Entries.Count; entryIndex++)
        {
            var entry = entity.Comp.Entries[entryIndex];
            if (!TryGetDelayMultiplier(entry, toolUid, out var delayMultiplier) ||
                GetTendableDamage((entity.Owner, damageableComponent), entry).GetTotal() <= entry.Threshold)
                continue;

            step = new KsWoundTendingStep(entryIndex, delayMultiplier);
            return true;
        }

        return false;
    }

    /// <summary>
    ///     The entry picked from the surgery menu, if the tool tends it, a stand-in too, and it has anything to tend.
    /// </summary>
    private bool TryGetSelectedStep(Entity<KsWoundTendingComponent> entity, EntityUid toolUid, out KsWoundTendingStep step)
    {
        step = default;
        if (entity.Comp.SelectedEntry is not { } entryIndex ||
            !TryGetDelayMultiplier(entity.Comp.Entries[entryIndex], toolUid, out var delayMultiplier))
        {
            return false;
        }

        step = new KsWoundTendingStep(entryIndex, delayMultiplier);
        return CanTendStep(entity, toolUid, step);
    }

    private void SetSelectedEntry(Entity<KsWoundTendingComponent> entity, int? entryIndex)
    {
        if (entity.Comp.SelectedEntry == entryIndex)
            return;

        entity.Comp.SelectedEntry = entryIndex;
        Dirty(entity);
    }

    /// <summary>
    ///     Whether a step that was chosen can still be taken: still open, still damaged, and the tool still as quick.
    /// </summary>
    private bool CanTendStep(Entity<KsWoundTendingComponent> entity, EntityUid toolUid, KsWoundTendingStep step)
    {
        if (!entity.Comp.Enabled ||
            step.Entry < 0 ||
            step.Entry >= entity.Comp.Entries.Count ||
            !_damageableQuery.TryComp(entity.Owner, out var damageableComponent))
            return false;

        var entry = entity.Comp.Entries[step.Entry];
        return TryGetDelayMultiplier(entry, toolUid, out var delayMultiplier) &&
               MathHelper.CloseTo(delayMultiplier, step.DelayMultiplier) &&
               GetTendableDamage((entity.Owner, damageableComponent), entry).GetTotal() > entry.Threshold;
    }

    private bool TryGetDelayMultiplier(KsWoundTendingEntry entry, EntityUid toolUid, out float delayMultiplier)
    {
        delayMultiplier = 1f;
        if (_toolSystem.HasQuality(toolUid, entry.Quality))
            return true;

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
        if (entry.Types is null)
        {
            return _damageableSystem.HealDistributed(entity.AsNullable(), -entry.Amount, entry.Group, userUid).GetTotal() < FixedPoint2.Zero;
        }

        var damage = GetTendableDamage(entity, entry);
        var total = damage.GetTotal();
        if (total <= FixedPoint2.Zero)
            return false;

        if (total > entry.Amount)
            damage *= entry.Amount / total;

        var healed = _damageableSystem.ChangeDamage(entity.AsNullable(), -damage, ignoreResistances: true, interruptsDoAfters: false, origin: userUid);
        return healed.GetTotal() < FixedPoint2.Zero;
    }

    private bool TryStartTending(Entity<KsWoundTendingComponent> entity, EntityUid userUid, EntityUid toolUid, KsWoundTendingStep step)
    {
        if (!_toolQuery.TryComp(toolUid, out var toolComponent))
            return false;

        var doAfterArgs = new DoAfterArgs(EntityManager,
            userUid,
            SharedToolSystem.KsGetUseDelay(toolComponent, entity.Comp.Delay * step.DelayMultiplier),
            new KsWoundTendingDoAfterEvent(step.Entry, step.DelayMultiplier),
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
            !entity.Comp.Enabled)
            return;

        if (TryGetSelectedStep(entity, args.Used, out var selectedStep))
        {
            args.Handled = TryStartTending(entity, args.User, args.Used, selectedStep);
            return;
        }

        if (!IsTendingTool(entity, args.Used))
            return;

        if (!TryGetStep(entity, args.Used, out var step))
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-wound-tending-nothing-to-tend"), entity.Owner, args.User);
            return;
        }

        args.Handled = TryStartTending(entity, args.User, args.Used, step);
    }

    [SubscribeLocalEvent]
    private void OnGetInteractionVerbs(Entity<KsWoundTendingComponent> entity, ref GetVerbsEvent<InteractionVerb> args)
    {
        if (!args.CanAccess ||
            !args.CanInteract ||
            args.Using is not { } toolUid ||
            !TryGetStep(entity, toolUid, out var step))
            return;

        var userUid = args.User;
        // An interaction verb, not a utility one: utility verbs are raised on the held tool, not the patient.
        args.Verbs.Add(new InteractionVerb
        {
            Act = () => TryStartTending(entity, userUid, toolUid, step),
            IconEntity = GetNetEntity(toolUid),
            Text = Loc.GetString("ks-wound-tending-verb"),
            Message = Loc.GetString("ks-wound-tending-verb-message"),
        });
    }

    /// <summary>
    ///     The surgery menu offers tending each entry with a <see cref="KsWoundTendingEntry.MenuLabel"/> that has
    ///         anything to tend, at its top.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnGetMenuOptions(Entity<KsWoundTendingComponent> entity, ref KsConstructionEdgeMenuGetExtraOptionsEvent args)
    {
        if (!entity.Comp.Enabled ||
            !_damageableQuery.TryComp(entity.Owner, out var damageableComponent))
            return;

        for (var entryIndex = 0; entryIndex < entity.Comp.Entries.Count; entryIndex++)
        {
            var entry = entity.Comp.Entries[entryIndex];
            if (entry.MenuLabel is not { } menuLabel ||
                GetTendableDamage((entity.Owner, damageableComponent), entry).GetTotal() <= entry.Threshold)
                continue;

            var quality = _prototypeManager.Index(entry.Quality);
            args.Options.Add(new KsConstructionEdgeMenuOption(
                MenuPrefix + entryIndex,
                menuLabel,
                Icon: entry.MenuIcon ?? quality.Icon,
                IconPrototype: quality.Spawn));
        }
    }

    /// <summary>
    ///     Chooses the entry picked in the surgery menu, as a surgery step is chosen, and tends it at once if the held
    ///         tool can.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnMenuSelected(Entity<KsWoundTendingComponent> entity, ref KsConstructionEdgeMenuExtraSelectedEvent args)
    {
        if (!args.Id.StartsWith(MenuPrefix))
        {
            SetSelectedEntry(entity, null);
            return;
        }

        if (!int.TryParse(args.Id.AsSpan(MenuPrefix.Length), out var entryIndex) ||
            entryIndex < 0 ||
            entryIndex >= entity.Comp.Entries.Count)
            return;

        SetSelectedEntry(entity, entryIndex);

        if (_handsSystem.TryGetActiveItem(args.User, out var toolUid) &&
            TryGetSelectedStep(entity, toolUid.Value, out var step))
        {
            TryStartTending(entity, args.User, toolUid.Value, step);
        }
    }

    /// <summary>
    ///     A surgery step picked instead replaces the tending chosen.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnEdgePicked(Entity<KsWoundTendingComponent> entity, ref KsConstructionEdgeMenuEdgePickedEvent args)
    {
        SetSelectedEntry(entity, null);
    }

    /// <summary>
    ///     Shows the tool the chosen tending takes, as a surgery step's is shown.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsWoundTendingComponent> entity, ref ExaminedEvent args)
    {
        if (!entity.Comp.Enabled ||
            entity.Comp.SelectedEntry is not { } entryIndex ||
            !_damageableQuery.TryComp(entity.Owner, out var damageableComponent))
        {
            return;
        }

        var entry = entity.Comp.Entries[entryIndex];
        if (GetTendableDamage((entity.Owner, damageableComponent), entry).GetTotal() <= entry.Threshold)
            return;

        args.PushMarkup(ToolConstructionGraphStep.KsToolStepMarkup(entry.Quality));
    }

    [SubscribeLocalEvent]
    private void OnDoAfterAttempt(Entity<KsWoundTendingComponent> entity, ref DoAfterAttemptEvent<KsWoundTendingDoAfterEvent> args)
    {
        if (args.Event.Used is not { } toolUid ||
            !CanTendStep(entity, toolUid, new KsWoundTendingStep(args.Event.Entry, args.Event.DelayMultiplier)))
            args.Cancel();
    }

    /// <remarks>
    ///     The attempt above is made every tick, right before a do-after completes, so a step whose wound has closed,
    ///         or whose tool has changed mode, is cancelled before it gets here.
    /// </remarks>
    [SubscribeLocalEvent]
    private void OnDoAfter(Entity<KsWoundTendingComponent> entity, ref KsWoundTendingDoAfterEvent args)
    {
        if (args.Cancelled ||
            args.Handled ||
            args.Used is not { } toolUid ||
            !_damageableQuery.TryComp(entity.Owner, out var damageableComponent))
            return;

        args.Handled = true;

        // Something can stop healing (no Injurable, a veto on BeforeDamageChangedEvent): don't go round forever.
        if (!Tend((entity.Owner, damageableComponent), entity.Comp.Entries[args.Entry], args.User))
            return;

        // Keep going while there's anything left this tool can tend at the same speed: a repeat keeps its delay.
        if (!TryGetStep(entity, toolUid, out var next) ||
            !MathHelper.CloseTo(next.DelayMultiplier, args.DelayMultiplier))
        {
            SetSelectedEntry(entity, null);
            return;
        }

        args.Entry = next.Entry;
        args.Repeat = true;

        if (_toolQuery.TryComp(toolUid, out var toolComponent))
            _audioSystem.PlayPredicted(toolComponent.UseSound, entity.Owner, args.User);
    }
}

/// <summary>
///     One thing a tool does to a patient: which of <see cref="KsWoundTendingComponent.Entries"/>, and how many times
///         longer than <see cref="KsWoundTendingComponent.Delay"/> it takes with this tool.
/// </summary>
public readonly record struct KsWoundTendingStep(int Entry, float DelayMultiplier);
