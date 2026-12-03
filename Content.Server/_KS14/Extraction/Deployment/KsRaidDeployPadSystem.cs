using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Popups;

namespace Content.Server._KS14.Extraction.Deployment;

/// <summary>
///     The server's side of the deploy pad: keeps each pad's networked raid state up to date as the rule changes phase,
///         sends whoever stands on a pad long enough into the open raid at one of its insertion tiles, and has every
///         pad say when a raid opens, closes and is cleared away. The pad speaks through popups rather than chat, so
///         what it says follows each player's language.
/// </summary>
public sealed partial class KsRaidDeployPadSystem : SharedKsRaidDeployPadSystem
{
    [Dependency] private KsExtractionRuleSystem _ruleSystem = default!;
    [Dependency] private KsRaidLayoutSystem _layoutSystem = default!;
    [Dependency] private KsRaidTravelSystem _travelSystem = default!;

    private static readonly LocId OpenMessage = "ks-extraction-pad-open";
    private static readonly LocId ClosingMessage = "ks-extraction-pad-closing";
    private static readonly LocId CyclingMessage = "ks-extraction-pad-cycling";

    protected override void Deploy(Entity<KsRaidDeployPadComponent> pad, EntityUid userUid)
    {
        // The client does not run this, so the refusal is the server's alone.
        if (!TryDeploy(userUid))
            Refuse(pad, userUid, predicted: false);
    }

    /// <summary>
    ///     Sends the mob into the open raid, at one of its insertion tiles. False, and the mob stays, if no raid is
    ///         open or the mob can't be moved.
    /// </summary>
    public bool TryDeploy(EntityUid mobUid)
    {
        if (!_ruleSystem.TryGetActiveRaid(out var rule, out var raidMap)
            || !_layoutSystem.TryPickInsertionTile(raidMap.AsNullable(), out var destination)
            || !_travelSystem.TryTravel(mobUid, destination))
            return false;

        var ev = new KsRaidDeployedEvent(rule.Owner, mobUid, raidMap.Owner);
        RaiseLocalEvent(ref ev);
        return true;
    }

    /// <summary>
    ///     A pad placed after the rule last changed phase starts from where the rule is now.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsRaidDeployPadComponent> entity, ref MapInitEvent args)
    {
        if (!_ruleSystem.TryGetActiveRule(out var rule))
            return;

        var (state, stateEnd) = GetPadState(rule.Comp.Phase, rule.Comp.PhaseEnd, rule.Comp.RaidIndex < rule.Comp.Raids.Count);
        SetState(entity, state, stateEnd);
    }

    [SubscribeLocalEvent]
    private void OnRaidPhaseChanged(ref KsRaidPhaseChangedEvent args)
    {
        // A handful of pads, once a phase.
        var (state, stateEnd) = GetPadState(args.Phase, args.PhaseEnd, args.RaidsLeft);
        var query = EntityQueryEnumerator<KsRaidDeployPadComponent>();
        while (query.MoveNext(out var padUid, out var padComponent))
        {
            SetState((padUid, padComponent), state, stateEnd);
        }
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

    private void PopupOnEveryPad(LocId message)
    {
        var query = EntityQueryEnumerator<KsRaidDeployPadComponent>();
        while (query.MoveNext(out var padUid, out _))
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create(message), padUid, type: PopupType.Medium);
        }
    }

    /// <summary>
    ///     What a pad shows for the rule's phase, and until when where that is known.
    /// </summary>
    private static (KsRaidPadState State, TimeSpan? StateEnd) GetPadState(KsRaidPhase phase, TimeSpan phaseEnd, bool raidsLeft)
    {
        return phase switch
        {
            KsRaidPhase.Active => (KsRaidPadState.Open, phaseEnd),
            KsRaidPhase.Collapsing => (KsRaidPadState.Closing, null),
            KsRaidPhase.Intermission when raidsLeft => (KsRaidPadState.Waiting, phaseEnd),
            KsRaidPhase.Generating => (KsRaidPadState.Preparing, null),
            _ => (KsRaidPadState.Offline, null),
        };
    }
}
