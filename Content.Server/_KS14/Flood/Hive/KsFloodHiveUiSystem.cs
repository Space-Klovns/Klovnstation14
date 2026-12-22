using Content.Server._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Hive;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.ActionBlocker;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Hive;

/// <summary>
/// Keeps open hive panels up to date, those of dead members included, and takes the overseer's directive from them.
/// </summary>
public sealed partial class KsFloodHiveUiSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private ISharedAdminLogManager _adminLogger = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodHiveSystem _hiveSystem = default!;
    [Dependency] private SharedUserInterfaceSystem _userInterfaceSystem = default!;

    private KsFloodHiveCensusEvent? _lastCensus;
    private TimeSpan _lastCensusTime;

    [SubscribeLocalEvent]
    private void OnDirective(Entity<KsFloodFormComponent> entity, ref KsFloodDirectiveMessage args)
    {
        if (args.Actor != entity.Owner || !HasComp<KsFloodOverseerComponent>(entity) || !IsViewing(entity) ||
            !IsValidDirective(args.Text))
            return;

        // The panel skips input validation, so that dead members get reports.
        if (!_actionBlockerSystem.CanInteract(entity.Owner, entity.Owner))
        {
            _formSystem.Refuse(entity, KsPopupMessage.Create("ks-flood-directive-unable"));
            return;
        }

        if (_gameTiming.CurTime < _hiveSystem.GetState().NextDirective)
        {
            _formSystem.Refuse(entity, KsPopupMessage.Create("ks-flood-directive-cooldown"));
            return;
        }

        var directive = args.Text.Trim();
        _hiveSystem.SetDirective(directive);
        _adminLogger.Add(LogType.Chat, LogImpact.Low,
            $"{ToPrettyString(entity.Owner):actor} set the Flood directive to: {directive}");
    }

    [SubscribeLocalEvent]
    private void OnReportRequest(Entity<KsFloodFormComponent> entity, ref KsFloodReportRequestMessage args)
    {
        if (args.Actor != entity.Owner || !IsViewing(entity))
            return;

        // The last count answers, so that opening a panel does not make the hive count itself again.
        if (_lastCensus is { } census && _gameTiming.CurTime - _lastCensusTime < KsFloodHiveSystem.CensusInterval)
            _userInterfaceSystem.ServerSendUiMessage(entity.Owner, KsFloodUiKey.Hive, CreateReport(census), entity.Owner);
        else
            _hiveSystem.RequestCensus();
    }

    [SubscribeLocalEvent]
    private void OnKsFloodHiveCensus(ref KsFloodHiveCensusEvent args)
    {
        _lastCensus = args;
        _lastCensusTime = _gameTiming.CurTime;
        KsFloodReportMessage? report = null;
        var query = EntityQueryEnumerator<ActorComponent, KsFloodFormComponent>();
        while (query.MoveNext(out var uid, out _, out _))
        {
            if (!IsViewing(uid))
                continue;

            report ??= CreateReport(args);
            _userInterfaceSystem.ServerSendUiMessage(uid, KsFloodUiKey.Hive, report, uid);
        }
    }

    private bool IsViewing(EntityUid uid)
        => !EntityManager.IsQueuedForDeletion(uid) &&
           _userInterfaceSystem.IsUiOpen(uid, KsFloodUiKey.Hive, uid);

    // The text comes from a client, which can send null whatever the field's type says.
    private static bool IsValidDirective(string? text)
    {
        if (text is not { Length: <= KsFloodDirectiveMessage.MaxLength })
            return false;

        foreach (var character in text)
        {
            if (char.IsControl(character))
                return false;
        }

        return true;
    }

    private KsFloodReportMessage CreateReport(in KsFloodHiveCensusEvent census)
    {
        var state = _hiveSystem.GetState();
        // Stage is the highest stage reached, even if the crew has since burned carpet.
        var next = state.Stage < state.Stages.Count ? state.Stages[state.Stage] : null;
        return new KsFloodReportMessage
        {
            Infected = state.InfectedHosts,
            Growing = census.Growing,
            Living = census.Living,
            Units = census.Units,
            Infectors = census.Infectors,
            PopulationCap = state.PopulationCap,
            Biomass = census.Carpet,
            Stage = state.Stage,
            NextStageCarpet = next?.Carpet ?? 0,
            NextStageInfections = next?.InfectedHosts ?? 0,
            Directive = state.Directive,
        };
    }
}
