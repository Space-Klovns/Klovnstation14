using Content.Shared.GameTicking;
using Robust.Shared.Network;

namespace Content.Server._KS14.FirstTime;

/// <summary>
/// Remembers what each player has already had this round, whichever mind or body they had it in.
/// </summary>
public sealed partial class KsFirstTimeSystem : EntitySystem
{
    private readonly HashSet<(NetUserId UserId, string Key)> _claimed = new();

    /// <summary>
    /// True the first time this round that this is called for the player and key, and false from then on.
    /// </summary>
    /// <param name="key">Names the occasion. Each feature uses its own.</param>
    public bool TryClaim(NetUserId userId, string key)
    {
        return _claimed.Add((userId, key));
    }

    [SubscribeLocalEvent]
    private void OnRoundRestartCleanup(RoundRestartCleanupEvent args)
    {
        _claimed.Clear();
    }
}
