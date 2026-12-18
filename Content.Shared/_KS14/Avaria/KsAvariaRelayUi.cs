using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Avaria;

[Serializable, NetSerializable]
public enum KsAvariaRelayUiKey : byte { Key }

[Serializable, NetSerializable]
public sealed class KsAvariaRelayUiState(EntProtoId? requested, int delivered, int required, bool active, bool complete, bool failed) : BoundUserInterfaceState
{
    public EntProtoId? Requested = requested;
    public int Delivered = delivered;
    public int Required = required;
    public bool Active = active;
    public bool Complete = complete;
    public bool Failed = failed;
}
