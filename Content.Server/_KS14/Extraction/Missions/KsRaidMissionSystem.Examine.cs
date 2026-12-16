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
        if (!args.IsInDetailsRange || !board.Comp.ShowInExamine)
            return;

        args.PushMarkup(Loc.GetString(board.Comp.ExamineHeader));
        if (board.Comp.Missions.Count == 0)
        {
            args.PushMarkup(Loc.GetString(board.Comp.ExamineEmpty));
            return;
        }

        foreach (var entry in board.Comp.Missions)
        {
            var lines = Describe(entry);
            args.PushMarkup(lines.Claimed
                ? Loc.GetString(board.Comp.ExamineTaken, ("objective", lines.Objective), ("name", lines.TakenBy))
                : Loc.GetString(board.Comp.ExamineOpen, ("objective", lines.Objective), ("reward", lines.Reward)));
        }
    }
}
