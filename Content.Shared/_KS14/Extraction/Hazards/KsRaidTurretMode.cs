using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Hazards;

/// <summary>
///     What a raid turret does: shoots the raid's intruders, sits dead, or shoots everyone.
/// </summary>
[Serializable, NetSerializable]
public enum KsRaidTurretMode : byte
{
    Armed,
    Off,
    Rogue,
}

[Serializable, NetSerializable]
public enum KsRaidTurretConsoleVisuals : byte
{
    Mode,
}

[Serializable, NetSerializable]
public enum KsRaidTurretConsoleVisualLayers : byte
{
    Screen,
}
