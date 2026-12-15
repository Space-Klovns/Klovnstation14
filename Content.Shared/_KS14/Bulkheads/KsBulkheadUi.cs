using System.Numerics;
using Content.Shared.Doors.Components;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Bulkheads;

[Serializable, NetSerializable]
public enum KsBulkheadUiKey : byte
{
    Key
}

[Serializable, NetSerializable]
public sealed class KsBulkheadToggleMessage(NetEntity target) : BoundUserInterfaceMessage
{
    public readonly NetEntity Target = target;
}

[Serializable, NetSerializable]
public sealed class KsBulkheadUiState(List<KsBulkheadGroup> groups) : BoundUserInterfaceState
{
    public readonly List<KsBulkheadGroup> Groups = groups;
}

[Serializable, NetSerializable]
public sealed record KsBulkheadGroup(List<KsBulkheadMarker> Markers, bool Moving, bool OpenOnToggle);

[Serializable, NetSerializable]
public readonly record struct KsBulkheadMarker(NetEntity Id, Vector2 Position, DoorState State)
{
    public bool IsOpen => State is DoorState.Open or DoorState.Opening or DoorState.Emagging;
}
