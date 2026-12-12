using Content.Client._KS14.Extraction.Scoring;
using Content.Shared._KS14.Extraction.Missions;
using Content.Shared._KS14.Extraction.Scoring;

namespace Content.Client._KS14.Extraction.Missions;

/// <summary>
///     Reads the missions the server mirrors onto boards, so a client shows and predicts from them, and keeps an open
///         board window following the list.
/// </summary>
public sealed partial class KsRaidMissionSystem : SharedKsRaidMissionSystem
{
    [Dependency] private SharedUserInterfaceSystem _uiSystem = default!;

    [SubscribeLocalEvent]
    private void OnBoardAfterState(Entity<KsRaidMissionBoardComponent> board, ref AfterAutoHandleStateEvent args)
    {
        // The server has said what became of the claims this client predicted.
        board.Comp.PendingClaims.Clear();

        if (_uiSystem.TryGetOpenUi<KsRaidMissionBoardBoundUserInterface>(board.Owner, KsRaidMissionBoardUiKey.Key, out var bui))
            bui.Update();

        // The hatch mirrors the board: a bounty another contractor took stops showing on an open sell window.
        if (_uiSystem.TryGetOpenUi<KsRaidSellPointBoundUserInterface>(board.Owner, KsRaidSellPointUiKey.Key, out var sellBui))
            sellBui.Refresh();
    }
}
