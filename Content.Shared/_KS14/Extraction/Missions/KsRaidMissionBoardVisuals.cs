using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Missions;

[Serializable, NetSerializable]
public enum KsRaidMissionBoardVisuals : byte
{
    /// <summary>
    ///     Int: how many posted missions are still unclaimed.
    /// </summary>
    OpenCount,
}
