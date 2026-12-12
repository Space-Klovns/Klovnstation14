using Content.Shared._KS14.Extraction.Missions;

namespace Content.Server._KS14.Extraction.Missions;

/// <summary>
///     Asks whether <see cref="User"/> may claim <see cref="Entry"/>, broadcast. Each <see cref="KsRaidMissionClaimPolicy"/>
///         has a system that answers for the entries of its policy, so a new policy adds a system and no edit to the
///         ledger's. Nobody answering means no: <see cref="Allowed"/> starts false. Pure.
/// </summary>
[ByRefEvent]
public record struct KsRaidCanClaimMissionEvent(KsRaidMissionEntry Entry, EntityUid User)
{
    public bool Allowed;
}
