using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Extraction.Missions;

/// <summary>
///     A copy of the posted missions, on a board and on anything else that must read them (the sell hatch). The
///         server's ledger is the authority and rewrites this whenever it changes; it is read-only in VV, where a
///         write would be overwritten and not seen by the ledger.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
[Access(typeof(SharedKsRaidMissionSystem))]
public sealed partial class KsRaidMissionBoardComponent : Component
{
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public List<KsRaidMissionEntry> Missions = new();

    /// <summary>
    ///     Missions this client's predicted sales already used, until the server's board says whether they were
    ///         claimed. Client only, not networked: it keeps a second predicted sale from showing a bonus the server
    ///         will not pay.
    /// </summary>
    [ViewVariables, Access(typeof(SharedKsRaidMissionSystem), typeof(Bounties.SharedKsRaidSellBountySystem))]
    public HashSet<int> PendingClaims = new();

    /// <summary>
    ///     Played from the board when new missions are posted.
    /// </summary>
    [DataField]
    public SoundSpecifier? PostedSound;
}
