using Content.Shared._KS14.Integrity;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server._KS14.Integrity;

/// <summary>
///     Turns a client's integrity report into a decision. A stub: the default decides nothing.
/// </summary>
/// <remarks>
///     Replace the registration in <c>KsServerContentIoC</c> to add a policy; nothing in
///         <see cref="KsIntegrityServerManager"/> changes. A policy must remember that
///         <see cref="KsIntegritySeverity.Definitive"/> is a claim about the client process, not about the
///         player's intent, and that every field of a report is client input.
/// </remarks>
public interface IKsIntegrityPolicy
{
    /// <summary>
    ///     Called for every report that passed the receiver's checks.
    /// </summary>
    void Evaluate(ICommonSession session, KsIntegrityReportMessage report);

    /// <summary>
    ///     Called when a challenge closes: answered in full, answered without its echo command, or not at all.
    /// </summary>
    void ChallengeClosed(ICommonSession session, KsIntegrityChallengeOutcome outcome);
}

/// <summary>
///     Decides nothing and does nothing.
/// </summary>
internal sealed class KsIntegrityNoPolicy : IKsIntegrityPolicy
{
    public void Evaluate(ICommonSession session, KsIntegrityReportMessage report)
    {
    }

    public void ChallengeClosed(ICommonSession session, KsIntegrityChallengeOutcome outcome)
    {
    }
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
