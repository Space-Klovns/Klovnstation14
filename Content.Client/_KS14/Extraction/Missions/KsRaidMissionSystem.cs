using Content.Shared._KS14.Extraction.Missions;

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
        if (_uiSystem.TryGetOpenUi<KsRaidMissionBoardBoundUserInterface>(board.Owner, KsRaidMissionBoardUiKey.Key, out var bui))
            bui.Update();
    }
}
