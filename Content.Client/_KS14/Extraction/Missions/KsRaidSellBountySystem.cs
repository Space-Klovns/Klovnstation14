using Content.Shared._KS14.Extraction.Missions;
using Content.Shared._KS14.Extraction.Missions.Bounties;
using Robust.Client.GameStates;

namespace Content.Client._KS14.Extraction.Missions;

/// <summary>
///     The client's end of the sell-item bounties: the shared bonus handler, so the sale the client predicts and the
///         bonus the hatch's window shows are what the server pays. Claiming is the server's alone; the claims a
///         predicted sale makes here last until the next applied state, after which every sale the server has not
///         handled yet is run again and claims again.
/// </summary>
public sealed partial class KsRaidSellBountySystem : KsSharedRaidSellBountySystem
{
    [Dependency] private IClientGameStateManager _gameStateManager = default!;

    public override void Initialize()
    {
        base.Initialize();
        _gameStateManager.GameStateApplied += OnGameStateApplied;
    }

    public override void Shutdown()
    {
        // The state manager outlives the system.
        _gameStateManager.GameStateApplied -= OnGameStateApplied;
        base.Shutdown();
    }

    private void OnGameStateApplied(GameStateAppliedArgs args)
    {
        var query = AllEntityQuery<KsRaidMissionBoardComponent>();
        while (query.MoveNext(out var boardUid, out var boardComponent))
        {
            ForgetPendingClaims((boardUid, boardComponent));
        }
    }
}
