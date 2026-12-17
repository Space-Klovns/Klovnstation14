using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Missions;

/// <summary>
///     Who can complete a mission.
/// </summary>
[Serializable, NetSerializable]
public enum KsRaidMissionClaimPolicy
{
    /// <summary>
    ///     The first to complete it claims it, then it is crossed off for everyone.
    /// </summary>
    First,
}
