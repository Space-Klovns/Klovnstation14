using System.Text;
using Content.Server._KS14.Extraction.Events;
using Content.Server.MapText;
using Content.Shared.Examine;

namespace Content.Server._KS14.Extraction.Scoring;

/// <summary>
///     Keeps the tally board's text in step with the ledger. The text is names and digits, so it is the same in every
///         language; what a board with nothing to show says is the map text's own localised default.
/// </summary>
public sealed partial class KsRaidLeaderboardSystem : EntitySystem
{
    [Dependency] private KsRaidScoringSystem _scoringSystem = default!;
    [Dependency] private MapTextSystem _mapTextSystem = default!;
    [Dependency] private EntityQuery<MapTextComponent> _mapTextQuery = default!;

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsRaidLeaderboardComponent> board, ref MapInitEvent args)
    {
        Refresh(board);
    }

    [SubscribeLocalEvent]
    private void OnScoreChanged(ref KsRaidScoreChangedEvent args)
    {
        RefreshAll();
    }

    /// <summary>
    ///     A ledger started or went, or a rule started or ended: every board shows the ledger now in use.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnLedgerChanged(ref KsRaidLedgerChangedEvent args)
    {
        RefreshAll();
    }

    private void RefreshAll()
    {
        var query = EntityQueryEnumerator<KsRaidLeaderboardComponent>();
        while (query.MoveNext(out var boardUid, out var boardComponent))
        {
            Refresh((boardUid, boardComponent));
        }
    }

    private void Refresh(Entity<KsRaidLeaderboardComponent> board)
    {
        if (!_mapTextQuery.TryComp(board.Owner, out var mapTextComponent))
            return;

        string? text = null;
        if (_scoringSystem.TryGetLedger(out var ledger))
        {
            var ranking = _scoringSystem.GetRanking(ledger);
            var rows = Math.Min(ranking.Count, board.Comp.Rows);
            var builder = new StringBuilder();
            for (var rank = 0; rank < rows; rank++)
            {
                if (rank > 0)
                    builder.Append('\n');

                builder.Append($"{rank + 1}. {ranking[rank].Entry.Name}  {ranking[rank].Entry.Score}");
            }

            if (rows > 0)
                text = builder.ToString();
        }

        _mapTextSystem.SetText((board.Owner, mapTextComponent), text);
    }

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsRaidLeaderboardComponent> board, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || !_scoringSystem.TryGetLedger(out var ledger))
            return;

        var ranking = _scoringSystem.GetRanking(ledger);
        if (ranking.Count == 0)
            return;

        args.PushMarkup(Loc.GetString("ks-extraction-board-examine-header"));

        var rows = Math.Min(ranking.Count, board.Comp.Rows);
        for (var rank = 0; rank < rows; rank++)
        {
            var entry = ranking[rank].Entry;
            args.PushMarkup(Loc.GetString("ks-extraction-board-examine-line",
                ("rank", rank + 1),
                ("name", entry.Name),
                ("score", entry.Score),
                ("extractions", entry.Extractions)));
        }
    }
}
