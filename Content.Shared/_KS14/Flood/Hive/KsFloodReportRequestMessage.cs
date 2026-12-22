using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Flood.Hive;

/// <summary>
/// Sent by a hive panel that has just opened, so that it is not blank until the next count of the hive.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsFloodReportRequestMessage : BoundUserInterfaceMessage;
