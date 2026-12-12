using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Chemistry.SmokeMachine;

[Serializable, NetSerializable]
public enum KsSmokeMachineUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public enum KsSmokeMachineVisuals : byte
{
    Running,
}

[Serializable, NetSerializable]
public sealed class KsSmokeMachineSetPowerMessage(bool on) : BoundUserInterfaceMessage
{
    public readonly bool On = on;
}

[Serializable, NetSerializable]
public sealed class KsSmokeMachineSetSettingMessage(int setting) : BoundUserInterfaceMessage
{
    public readonly int Setting = setting;
}

[Serializable, NetSerializable]
public sealed class KsSmokeMachinePurgeMessage : BoundUserInterfaceMessage;
