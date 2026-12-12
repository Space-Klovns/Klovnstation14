using Content.Shared._KS14.Extraction.Missions;
using Content.Shared.Examine;

namespace Content.Server._KS14.Extraction.Missions;

public sealed partial class KsRaidMissionSystem
{
    /// <summary>
    ///     The board's list as examine text: one line a mission, with who took it. Examine runs inside the examiner's
    ///         culture scope, so the lines follow their language and not the server's.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnBoardExamined(Entity<KsRaidMissionBoardComponent> board, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        args.PushMarkup(Loc.GetString("ks-extraction-mission-examine-header"));
        if (board.Comp.Missions.Count == 0)
        {
            args.PushMarkup(Loc.GetString("ks-extraction-mission-board-empty"));
            return;
        }

        foreach (var entry in board.Comp.Missions)
        {
            var lines = Describe(entry);
            args.PushMarkup(lines.Claimed
                ? Loc.GetString("ks-extraction-mission-examine-taken", ("objective", lines.Objective), ("name", lines.TakenBy ?? string.Empty))
                : Loc.GetString("ks-extraction-mission-examine-open", ("objective", lines.Objective), ("reward", lines.Reward)));
        }
    }
}
