using Robust.Shared.Network;

namespace Content.Server._KS14.Extraction.Scoring;

/// <summary>
///     Who has scored what, and how much scrip each player holds, for one extraction round. Sits on the rule entity
///         and dies with it. Written by <see cref="KsRaidScoringSystem"/> only.
/// </summary>
[RegisterComponent, Access(typeof(KsRaidScoringSystem))]
public sealed partial class KsRaidLedgerComponent : Component
{
    /// <summary>
    ///     The key of the scrip in a body's vendor points. Must equal the fence's <c>pointsType</c>.
    /// </summary>
    [DataField]
    public string PointsType = "KsRaidScrip";

    /// <summary>
    ///     Scrip a player has before they sell anything.
    /// </summary>
    [DataField]
    public int StartingScrip;

    /// <summary>
    ///     Scrip paid per unit of price, when loot is sold. Copied onto every sell hatch when the ledger starts, so
    ///         clients know it: read-only in VV, where a change would leave the hatches paying the old rate.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadOnly)]
    public float SellRate = 1f;

    /// <summary>
    ///     Score per unit of price, when loot is extracted.
    /// </summary>
    [DataField]
    public float ScoreRate = 1f;

    /// <summary>
    ///     Players listed in the round end text.
    /// </summary>
    [DataField]
    public int RoundEndRows = 10;

    [ViewVariables]
    public Dictionary<NetUserId, KsRaidLedgerEntry> Entries = new();
}

public sealed class KsRaidLedgerEntry
{
    public int Score;
    public int Scrip;
    public int Extractions;
    public string Name = string.Empty;
}
