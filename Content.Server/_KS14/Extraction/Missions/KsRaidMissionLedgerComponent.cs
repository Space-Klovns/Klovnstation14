using Content.Shared._KS14.Extraction.Missions;

namespace Content.Server._KS14.Extraction.Missions;

/// <summary>
///     The missions posted for a round: what posts them, and what is posted. Sits on the rule entity and dies with
///         it. Written by <see cref="KsRaidMissionSystem"/> only; boards hold copies of <see cref="Missions"/>.
/// </summary>
[RegisterComponent, Access(typeof(KsRaidMissionSystem))]
public sealed partial class KsRaidMissionLedgerComponent : Component
{
    [DataField]
    public List<KsRaidMissionGenerator> Generators = new();

    /// <summary>
    ///     The chat line everyone gets when new missions are posted. Null: none.
    /// </summary>
    [DataField]
    public LocId? PostedMessage;

    /// <summary>
    ///     The colour of that line; null: the chat's own.
    /// </summary>
    [DataField]
    public Color? PostedColor;

    /// <summary>
    ///     Replaced whenever a raid starts, and kept through the intermission after it, so the raid's haul still sells
    ///         against it.
    /// </summary>
    [ViewVariables]
    public List<KsRaidMissionEntry> Missions = new();
}
