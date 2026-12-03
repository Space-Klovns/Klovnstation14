using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Deployment;

/// <summary>
///     Sends whoever stands on a deploy pad long enough into the open raid, at one of its insertion tiles. The pad
///         speaks through popups rather than chat, so what it says follows each player's language.
/// </summary>
public sealed partial class KsRaidDeployPadSystem : EntitySystem
{
    [Dependency] private KsExtractionRuleSystem _ruleSystem = default!;
    [Dependency] private KsRaidLayoutSystem _layoutSystem = default!;
    [Dependency] private KsRaidTravelSystem _travelSystem = default!;
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;

    private const string ClosedMessage = "ks-extraction-pad-closed";
    private const string ChargingMessage = "ks-extraction-pad-charging";
    private const string OpenMessage = "ks-extraction-pad-open";
    private const string ClosingMessage = "ks-extraction-pad-closing";
    private const string CyclingMessage = "ks-extraction-pad-cycling";
    private const string ExamineMessage = "ks-extraction-pad-examine";

    [SubscribeLocalEvent]
    private void OnActivate(Entity<KsRaidDeployPadComponent> entity, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex)
            return;

        args.Handled = true;

        if (!_ruleSystem.TryGetActiveRaid(out _, out _))
        {
            PopupClosed(entity, args.User);
            return;
        }

        var doAfter = new DoAfterArgs(EntityManager, args.User, entity.Comp.DeployDelay, new KsRaidDeployDoAfterEvent(), entity, target: entity)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = false,
        };

        if (_doAfterSystem.TryStartDoAfter(doAfter))
            _popupSystem.PopupEntity(KsPopupMessage.Create(ChargingMessage, ("user", args.User)), entity, PopupType.Medium);
    }

    [SubscribeLocalEvent]
    private void OnDeployDoAfter(Entity<KsRaidDeployPadComponent> entity, ref KsRaidDeployDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled)
            return;

        args.Handled = true;

        // The raid may have closed while the pad charged.
        if (!TryDeploy(args.User))
            PopupClosed(entity, args.User);
    }

    /// <summary>
    ///     Sends the mob into the open raid, at one of its insertion tiles. False, and the mob stays, if no raid is
    ///         open or the mob can't be moved.
    /// </summary>
    public bool TryDeploy(EntityUid mobUid)
    {
        if (!_ruleSystem.TryGetActiveRaid(out var rule, out var raidMap)
            || !_layoutSystem.TryPickInsertionTile(new Entity<KsRaidMapComponent?, MapGridComponent?>(raidMap.Owner, raidMap.Comp, null), out var destination)
            || !_travelSystem.TryTravel(mobUid, destination))
            return false;

        var ev = new KsRaidDeployedEvent(rule.Owner, mobUid, raidMap.Owner);
        RaiseLocalEvent(ref ev);
        return true;
    }

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsRaidDeployPadComponent> entity, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        var (state, minutes) = GetState();
        args.PushMarkup(Loc.GetString(ExamineMessage, ("state", state), ("minutes", minutes)));
    }

    [SubscribeLocalEvent]
    private void OnRaidStarted(ref KsRaidStartedEvent args)
    {
        PopupOnEveryPad(OpenMessage);
    }

    [SubscribeLocalEvent]
    private void OnRaidEnding(ref KsRaidEndingEvent args)
    {
        PopupOnEveryPad(ClosingMessage);
    }

    [SubscribeLocalEvent]
    private void OnRaidEnded(ref KsRaidEndedEvent args)
    {
        PopupOnEveryPad(CyclingMessage);
    }

    private void PopupOnEveryPad(string message)
    {
        var query = EntityQueryEnumerator<KsRaidDeployPadComponent>();
        while (query.MoveNext(out var padUid, out _))
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create(message), padUid, PopupType.Medium);
        }
    }

    private void PopupClosed(EntityUid padUid, EntityUid userUid)
    {
        var (state, minutes) = GetState();
        _popupSystem.PopupEntity(KsPopupMessage.Create(ClosedMessage, ("state", state), ("minutes", minutes)), padUid, userUid, PopupType.SmallCaution);
    }

    /// <summary>
    ///     What the pad says about the round's raids: a state for the locale selectors, and the minutes, rounded up,
    ///         until the open raid closes or the next one opens (0 where neither applies).
    /// </summary>
    private (string State, int Minutes) GetState()
    {
        if (!_ruleSystem.TryGetActiveRule(out var rule))
            return ("offline", 0);

        switch (rule.Comp.Phase)
        {
            case KsRaidPhase.Active:
                return ("open", ToMinutes(_ruleSystem.GetTimeRemaining(rule.AsNullable())));
            case KsRaidPhase.Collapsing:
                return ("closing", 0);
            case KsRaidPhase.Intermission when rule.Comp.RaidIndex < rule.Comp.Raids.Count:
                return ("waiting", ToMinutes(_ruleSystem.GetTimeUntilNextRaid(rule.AsNullable())));
            case KsRaidPhase.Generating:
                return ("preparing", 0);
            default:
                return ("offline", 0);
        }
    }

    private static int ToMinutes(TimeSpan? time)
    {
        return time is { } value ? Math.Max(1, (int) Math.Ceiling(value.TotalMinutes)) : 0;
    }
}
