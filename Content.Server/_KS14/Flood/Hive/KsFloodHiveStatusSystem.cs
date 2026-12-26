using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Hive;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Robust.Shared.Player;

namespace Content.Server._KS14.Flood.Hive;

/// <summary>
/// Tells every member that a player controls how the hive is doing, and takes the overseer's directive into it.
/// </summary>
public sealed partial class KsFloodHiveStatusSystem : KsSharedFloodHiveStatusSystem
{
    [Dependency] private ISharedAdminLogManager _adminLogger = default!;
    [Dependency] private KsFloodHiveSystem _hiveSystem = default!;

    private KsFloodHiveCensusEvent? _lastCensus;

    [SubscribeLocalEvent]
    private void OnKsFloodHiveCensus(ref KsFloodHiveCensusEvent args)
    {
        _lastCensus = args;
        KsFloodHiveReport? report = null;
        var query = EntityQueryEnumerator<ActorComponent, KsFloodHiveStatusComponent>();
        while (query.MoveNext(out var uid, out _, out var statusComponent))
        {
            report ??= CreateReport(args);
            SetStatus((uid, statusComponent), report.Value, _hiveSystem.GetState().NextDirective);
        }
    }

    // A body that a player only now takes does not wait for the next count.
    [SubscribeLocalEvent]
    private void OnPlayerAttached(PlayerAttachedEvent args)
    {
        if (_lastCensus is { } census && TryComp<KsFloodHiveStatusComponent>(args.Entity, out var statusComponent))
            SetStatus((args.Entity, statusComponent), CreateReport(census), _hiveSystem.GetState().NextDirective);
    }

    /// <inheritdoc/>
    protected override TimeSpan GetNextDirective(Entity<KsFloodHiveStatusComponent> entity)
        => _hiveSystem.GetState().NextDirective;

    /// <inheritdoc/>
    protected override void SetDirective(Entity<KsFloodHiveStatusComponent> entity, string directive)
    {
        _hiveSystem.SetDirective(directive);
        base.SetDirective(entity, directive);
        _adminLogger.Add(LogType.Chat, LogImpact.Low,
            $"{ToPrettyString(entity.Owner):actor} set the Flood directive to: {directive}");
    }

    private KsFloodHiveReport CreateReport(in KsFloodHiveCensusEvent census)
    {
        var state = _hiveSystem.GetState();
        // Stage is the highest stage reached, even if the crew has since burned carpet.
        var next = state.Stage < state.Stages.Count ? state.Stages[state.Stage] : null;
        return new KsFloodHiveReport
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
            DirectiveCooldown = state.DirectiveCooldown,
        };
    }
}
