using Content.Shared._KS14.Integrity;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server._KS14.Integrity;

/// <summary>
///     Turns clients' integrity reports into decisions: <see cref="KsIntegrityAdminPolicy"/> unless replaced in
///         <c>KsServerContentIoC</c>.
/// </summary>
/// <remarks>
///     A policy must remember that <see cref="KsIntegritySeverity.Definitive"/> is a claim about the client process,
///         not about the player's intent, and that every field of a report is client input.
/// </remarks>
public interface IKsIntegrityPolicy
{
    /// <summary>
    ///     Raised when what <see cref="GetStatus"/> says about a connected player has changed.
    /// </summary>
    event Action<ICommonSession>? StatusChanged;

    void Initialize();

    void Update();

    /// <summary>
    ///     Whether <paramref name="session"/> is left alone: sent no challenge, and its reports dropped unread.
    /// </summary>
    bool IsExempt(ICommonSession session);

    /// <summary>
    ///     Whether <see cref="IsExempt"/> can be trusted yet. Nobody is challenged before it can.
    /// </summary>
    bool IsReady(ICommonSession session);

    KsIntegrityStatus GetStatus(NetUserId userId);

    /// <summary>
    ///     What was found on <paramref name="userId"/>'s client, for an admin to read. Empty if nothing was.
    /// </summary>
    string GetEvidence(NetUserId userId);

    /// <summary>
    ///     Drops everything held against <paramref name="session"/>'s account.
    /// </summary>
    void Forget(ICommonSession session);

    /// <summary>
    ///     Called for every report that passed the receiver's checks.
    /// </summary>
    void Evaluate(ICommonSession session, KsIntegrityReportMessage report);

    /// <summary>
    ///     Called when a challenge closes: answered in full, answered without every check it asked for or without its
    ///         echo command, or not at all.
    /// </summary>
    void ChallengeClosed(ICommonSession session, KsIntegrityChallengeOutcome outcome);

    /// <summary>
    ///     Called when a report was dropped for being malformed, with the reason.
    /// </summary>
    void ReportRefused(ICommonSession session, KsIntegrityReportVerdict verdict);
}

/// <summary>
///     Remembers which account was issued which persistence token. A stub: the default forgets at restart, so
///         "this account's token never came back" means nothing across one until a real store exists.
/// </summary>
public interface IKsIntegrityTokenStore
{
    /// <summary>
    ///     The token last issued to <paramref name="userId"/>, if any.
    /// </summary>
    bool TryGetToken(NetUserId userId, out byte[] token);

    void SetToken(NetUserId userId, byte[] token);
}

/// <summary>
///     Keeps tokens in memory, until the server restarts.
/// </summary>
internal sealed class KsIntegrityMemoryTokenStore : IKsIntegrityTokenStore
{
    private readonly Dictionary<NetUserId, byte[]> _tokens = new();

    public bool TryGetToken(NetUserId userId, out byte[] token)
    {
        if (_tokens.TryGetValue(userId, out var known))
        {
            token = known;
            return true;
        }

        token = Array.Empty<byte>();
        return false;
    }

    public void SetToken(NetUserId userId, byte[] token)
    {
        _tokens[userId] = token;
    }
}
