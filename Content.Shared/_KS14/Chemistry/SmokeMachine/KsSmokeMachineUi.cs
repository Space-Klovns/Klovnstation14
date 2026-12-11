using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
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

/// <summary>
///     Raw values for the window: it formats them and sizes its setting buttons from <see cref="MaxSetting"/>.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsSmokeMachineBuiState : BoundUserInterfaceState
{
    public bool On;
    public int Setting;
    public int MaxSetting;
    public int RangePerSetting;
    public FixedPoint2 Volume;
    public FixedPoint2 MaxVolume;
    public List<ReagentQuantity> Contents = new();
}
