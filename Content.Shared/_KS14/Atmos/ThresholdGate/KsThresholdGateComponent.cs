using Content.Shared.Atmos;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Atmos.ThresholdGate;

/// <summary>
///     A one-way gate that lets gas and liquid down from its inlet to its outlet while its inlet passes the criteria
///         it is set to: the temperature being inside a band (a target and tolerance, or its two ends, depending on its
///         <see cref="TemperatureMode"/>), the pressure being at or above a threshold, or both at once. Each criterion
///         can be flipped on its own. <see cref="AllowedCriteria"/> limits which criteria a gate offers.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(raiseAfterAutoHandleState: true)]
[Access(typeof(KsSharedThresholdGateSystem))]
public sealed partial class KsThresholdGateComponent : Component
{
    /// <seealso cref="KsSharedThresholdGateSystem.SetEnabled"/>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public bool Enabled;

    /// <summary>
    ///     The criteria this gate can be set to use. A gate that offers only one of them is a single-purpose gate.
    /// </summary>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public KsThresholdGateCriteria AllowedCriteria = KsThresholdGateCriteria.Both;

    /// <summary>
    ///     Which criteria are in force. <see cref="KsThresholdGateCriteria.Both"/> opens only while both pass.
    ///         Always within <see cref="AllowedCriteria"/>.
    /// </summary>
    /// <seealso cref="KsSharedThresholdGateSystem.SetCriteria"/>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public KsThresholdGateCriteria Criteria = KsThresholdGateCriteria.Temperature;

    /// <seealso cref="KsSharedThresholdGateSystem.SetTemperatureMode"/>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public KsThresholdGateTemperatureMode TemperatureMode = KsThresholdGateTemperatureMode.Tolerance;

    /// <summary>
    ///     Kelvin. In <see cref="KsThresholdGateTemperatureMode.Tolerance"/>, the middle of the band that passes.
    /// </summary>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public float TargetTemperature = Atmospherics.T0C;

    /// <summary>
    ///     kPa. The pressure criterion passes while the inlet is at or above this, or below it when
    ///         <see cref="PressureInverted"/>.
    /// </summary>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public float PressureThreshold = Atmospherics.OneAtmosphere;

    /// <summary>
    ///     Kelvin. In <see cref="KsThresholdGateTemperatureMode.Tolerance"/>, how far from <see cref="TargetTemperature"/> the gate
    ///         stays open, either way.
    /// </summary>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public float Tolerance = 10f;

    /// <summary>
    ///     Kelvin. In <see cref="KsThresholdGateTemperatureMode.Range"/>, the bottom of the range that passes.
    /// </summary>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public float RangeMinimum = Atmospherics.T0C;

    /// <summary>
    ///     Kelvin. In <see cref="KsThresholdGateTemperatureMode.Range"/>, the top of the range that passes.
    /// </summary>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public float RangeMaximum = Atmospherics.T20C;

    /// <summary>
    ///     The top of every threshold's scale: finite, so it can be clamped to and shown, and far beyond anything a pipe holds.
    /// </summary>
    public const float PracticallyInfinite = 1e9f;

    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public float MinTemperature;

    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public float MaxTemperature = KsThresholdGateComponent.PracticallyInfinite;

    /// <summary>
    ///     If true, the temperature criterion passes outside its band rather than inside it.
    /// </summary>
    /// <seealso cref="KsSharedThresholdGateSystem.SetTemperatureInverted"/>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public bool TemperatureInverted;

    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public float MinPressure;

    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public float MaxPressure = KsThresholdGateComponent.PracticallyInfinite;

    /// <summary>
    ///     If true, the pressure criterion passes below its threshold rather than at or above it.
    /// </summary>
    /// <seealso cref="KsSharedThresholdGateSystem.SetPressureInverted"/>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public bool PressureInverted;

    /// <summary>
    ///     Whether anything crossed the gate on its last update, which is what the sprite shows.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public bool Flowing;

    [DataField]
    public string InletName = "inlet";

    [DataField]
    public string OutletName = "outlet";

    /// <summary>
    ///     Units of liquid per second per square root kPa that cross the gate by the orifice law, apart from its gas.
    /// </summary>
    [DataField]
    public float LiquidConductance = Content.Shared._KS14.Fluidmos.KsFluidmos.DefaultLiquidConductance;
}

/// <summary>
///     Which things a gate measures: the criteria it is using, or the ones it offers.
/// </summary>
[Flags]
[Serializable, NetSerializable]
public enum KsThresholdGateCriteria : byte
{
    Temperature = 1,
    Pressure = 2,

    /// <summary>
    ///     Open only while both criteria pass.
    /// </summary>
    Both = Temperature | Pressure,
}

[Serializable, NetSerializable]
public enum KsThresholdGateTemperatureMode : byte
{
    /// <summary>
    ///     Open within <see cref="KsThresholdGateComponent.Tolerance"/> of
    ///         <see cref="KsThresholdGateComponent.TargetTemperature"/>.
    /// </summary>
    Tolerance,

    /// <summary>
    ///     Open between <see cref="KsThresholdGateComponent.RangeMinimum"/> and
    ///         <see cref="KsThresholdGateComponent.RangeMaximum"/>.
    /// </summary>
    Range,
}

[Serializable, NetSerializable]
public enum KsThresholdGateUiKey : byte
{
    Key,
}

/// <summary>
///     What the gate's inlet holds, for the window's status section. Sent by the server while the window is open.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsThresholdGateBuiState(float inletTemperature, float inletPressure) : BoundUserInterfaceState
{
    public float InletTemperature { get; } = inletTemperature;
    public float InletPressure { get; } = inletPressure;
}

[Serializable, NetSerializable]
public sealed class KsThresholdGateToggleStatusMessage(bool enabled) : BoundUserInterfaceMessage
{
    public bool Enabled { get; } = enabled;
}

[Serializable, NetSerializable]
public sealed class KsThresholdGateChangeTargetAndToleranceMessage(float temperature, float tolerance) : BoundUserInterfaceMessage
{
    public float Temperature { get; } = temperature;
    public float Tolerance { get; } = tolerance;
}

[Serializable, NetSerializable]
public sealed class KsThresholdGateChangeTemperatureModeMessage(KsThresholdGateTemperatureMode mode) : BoundUserInterfaceMessage
{
    public KsThresholdGateTemperatureMode Mode { get; } = mode;
}

[Serializable, NetSerializable]
public sealed class KsThresholdGateChangeCriteriaMessage(KsThresholdGateCriteria criteria) : BoundUserInterfaceMessage
{
    public KsThresholdGateCriteria Criteria { get; } = criteria;
}

[Serializable, NetSerializable]
public sealed class KsThresholdGateChangePressureMessage(float pressure) : BoundUserInterfaceMessage
{
    public float Pressure { get; } = pressure;
}

[Serializable, NetSerializable]
public sealed class KsThresholdGateSetTemperatureInvertedMessage(bool inverted) : BoundUserInterfaceMessage
{
    public bool Inverted { get; } = inverted;
}

[Serializable, NetSerializable]
public sealed class KsThresholdGateSetPressureInvertedMessage(bool inverted) : BoundUserInterfaceMessage
{
    public bool Inverted { get; } = inverted;
}

[Serializable, NetSerializable]
public sealed class KsThresholdGateChangeRangeMessage(float minimum, float maximum) : BoundUserInterfaceMessage
{
    public float Minimum { get; } = minimum;
    public float Maximum { get; } = maximum;
}

[Serializable, NetSerializable]
public enum KsThresholdGateVisuals : byte
{
    State,
}

[Serializable, NetSerializable]
public enum KsThresholdGateState : byte
{
    Off,
    On,
    Flowing,
}
