using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Hive;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.ActionBlocker;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.Popups;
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
    [Dependency] private KsFloodHiveSystem _hiveSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedUserInterfaceSystem _userInterfaceSystem = default!;

    [SubscribeLocalEvent]
    private void OnDirective(Entity<KsFloodFormComponent> entity, ref KsFloodDirectiveMessage args)
    {
        if (args.Actor != entity.Owner || !HasComp<KsFloodOverseerComponent>(entity) || !IsViewing(entity) ||
            // The panel skips input validation, so that dead members get reports.
            !_actionBlockerSystem.CanInteract(entity.Owner, entity.Owner) ||
            !IsValidDirective(args.Text))
            return;

        if (_gameTiming.CurTime < _hiveSystem.GetState().NextDirective)
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-flood-directive-cooldown"), entity, entity);
            return;
        }

        var hive = _hiveSystem.EnsureHive();
        hive.Comp.Directive = args.Text.Trim();
        hive.Comp.NextDirective = _gameTiming.CurTime + hive.Comp.DirectiveCooldown;
        _adminLogger.Add(LogType.Chat, LogImpact.Low,
            $"{ToPrettyString(entity.Owner):actor} set the Flood directive to: {hive.Comp.Directive}");
        _hiveSystem.RequestCensus();
    }

    [SubscribeLocalEvent]
    private void OnReportRequest(Entity<KsFloodFormComponent> entity, ref KsFloodReportRequestMessage args)
    {
        if (args.Actor == entity.Owner)
            _hiveSystem.RequestCensus();
    }

    [SubscribeLocalEvent]
    private void OnKsFloodHiveCensus(ref KsFloodHiveCensusEvent args)
    {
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
