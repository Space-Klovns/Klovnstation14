namespace Content.Server._KS14.Extraction.Scoring;

/// <summary>
///     A board that shows the round's ranking as map text, and in full when it is examined. Wants a <c>MapText</c>.
/// </summary>
[RegisterComponent, Access(typeof(KsRaidLeaderboardSystem))]
public sealed partial class KsRaidLeaderboardComponent : Component
{
    /// <summary>
    ///     Players shown.
    /// </summary>
    [DataField]
    public int Rows = 8;
}
