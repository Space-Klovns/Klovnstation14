using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Extraction.Missions;

/// <summary>
///     A copy of the posted missions, on a board and on anything else that must read them (the sell hatch). The
///         server's ledger is the authority and rewrites this whenever it changes; it is read-only in VV, where a
///         write would be overwritten and not seen by the ledger.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
[Access(typeof(KsSharedRaidMissionSystem))]
public sealed partial class KsRaidMissionBoardComponent : Component
{
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public List<KsRaidMissionEntry> Missions = new();

    /// <summary>
    ///     Missions this client's predicted sales already used, until the next game state the client applies (the
    ///         server's board then says whether they were claimed; <see cref="Bounties.KsSharedRaidSellBountySystem.ForgetPendingClaims"/>). Client only, not networked: it keeps a second predicted sale from showing a bonus the server
    ///         will not pay.
    /// </summary>
    [ViewVariables, Access(typeof(KsSharedRaidMissionSystem), typeof(Bounties.KsSharedRaidSellBountySystem))]
    public HashSet<int> PendingClaims = new();

    /// <summary>
    ///     Played from the board when new missions are posted.
    /// </summary>
    [DataField]
    public SoundSpecifier? PostedSound;

    /// <summary>
    ///     Whether examining the board lists the missions. Off on a board whose own window says it better (the sell
    ///         hatch).
    /// </summary>
    [DataField]
    public bool ShowInExamine = true;

    /// <summary>
    ///     The examine list's lines. Header: none. Open: <c>$objective</c>, <c>$reward</c>. Taken: <c>$objective</c>,
    ///         <c>$name</c>. Empty: none.
    /// </summary>
    [DataField]
    public LocId ExamineHeader = "ks-extraction-mission-examine-header";

    [DataField]
    public LocId ExamineEmpty = "ks-extraction-mission-board-empty";

    [DataField]
    public LocId ExamineOpen = "ks-extraction-mission-examine-open";

    [DataField]
    public LocId ExamineTaken = "ks-extraction-mission-examine-taken";
}
