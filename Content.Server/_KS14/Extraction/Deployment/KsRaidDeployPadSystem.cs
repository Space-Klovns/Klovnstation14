using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Popups;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Deployment;

/// <summary>
///     The server's side of the deploy pad: keeps each pad's networked raid state up to date, sends whoever stands on
///         a pad long enough into the open raid at one of its insertion tiles, and has every pad say when a raid opens,
///         closes and is cleared away. The pad speaks through popups rather than chat, so what it says follows each
///         player's language.
/// </summary>
public sealed partial class KsRaidDeployPadSystem : SharedKsRaidDeployPadSystem
{
    [Dependency] private KsExtractionRuleSystem _ruleSystem = default!;
    [Dependency] private KsRaidLayoutSystem _layoutSystem = default!;
    [Dependency] private KsRaidTravelSystem _travelSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;

    private const string OpenMessage = "ks-extraction-pad-open";
    private const string ClosingMessage = "ks-extraction-pad-closing";
    private const string CyclingMessage = "ks-extraction-pad-cycling";

    public override void Initialize()
    {
        base.Initialize();

        // The rule and generation change phase in their updates: syncing after them, the pads say so the same tick.
        UpdatesAfter.Add(typeof(KsExtractionRuleSystem));
        UpdatesAfter.Add(typeof(KsRaidGenerationSystem));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // A handful of pads; the state is only dirtied when it changes.
        var (state, stateEnd) = GetRaidState();
        var query = EntityQueryEnumerator<KsRaidDeployPadComponent>();
        while (query.MoveNext(out var padUid, out var pad))
        {
            SetState((padUid, pad), state, stateEnd);
        }
    }

    protected override void Deploy(Entity<KsRaidDeployPadComponent> pad, EntityUid userUid)
    {
        if (!TryDeploy(userUid))
            Refuse(pad, userUid);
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

    /// <summary>
    ///     What the round's raids are doing, and until when where that is known.
    /// </summary>
    private (KsRaidPadState State, TimeSpan? StateEnd) GetRaidState()
    {
        if (!_ruleSystem.TryGetActiveRule(out var rule))
            return (KsRaidPadState.Offline, null);

        return rule.Comp.Phase switch
        {
            KsRaidPhase.Active => (KsRaidPadState.Open, rule.Comp.PhaseEnd),
            KsRaidPhase.Collapsing => (KsRaidPadState.Closing, null),
            KsRaidPhase.Intermission when rule.Comp.RaidIndex < rule.Comp.Raids.Count => (KsRaidPadState.Waiting, rule.Comp.PhaseEnd),
            KsRaidPhase.Generating => (KsRaidPadState.Preparing, null),
            _ => (KsRaidPadState.Offline, null),
        };
    }
}
