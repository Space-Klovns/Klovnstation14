using Content.Shared.Anomaly;
using Content.Shared.Atmos;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Anomaly.Components;

/// <summary>
/// This component allows an anomaly to interact with the gases in its environment.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class AnomalyGasConsumerComponent : Component
{
    #region Configuration
    /// <summary>
    /// Pressure required (in kPa) to start triggering effects.
    /// </summary>
    [DataField("minPressureThreshold")]
    public float MinPressureThreshold = 10f;

    /// <summary>
    /// Pressure at which the gas effect reaches 100% scaling.
    /// </summary>
    [DataField("maxPressureCap")]
    public float MaxPressureCap = 500f;

    /// <summary>
    /// Baseline moles of dominant gas removed per second at 100% scaling.
    /// </summary>
    [DataField("consumptionRate")]
    public float ConsumptionRate = 1.0f;

    /// <summary>
    /// Penalty multiplier applied to the secondary gas effect.
    /// </summary>
    [DataField("secondaryGasPenalty")]
    public float SecondaryGasPenalty = 0.5f;

    /// <summary>
    /// How often the anomaly checks the atmosphere.
    /// Capped between 0.5 and 2.0 in logic.
    /// </summary>
    [DataField("updateInterval")]
    public TimeSpan UpdateInterval = TimeSpan.FromSeconds(1);
    #endregion

    #region Gameplay State
    /// <summary>
    /// The primary gas currently affecting the anomaly.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public Gas? PrimaryGas;

    /// <summary>
    /// The secondary gas currently affecting the anomaly.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public Gas? SecondaryGas;

    /// <summary>
    /// The strength of the primary gas effect (0.0 to 1.0), based on pressure.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public float PrimaryScalingFactor = 0f;

    /// <summary>
    /// The strength of the secondary gas effect (0.0 to 1.0), based on pressure.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public float SecondaryScalingFactor = 0f;

    [AutoNetworkedField] public float PointMultiplier = 1f;

    /// <summary>
    /// How many times as often the anomaly pulses.
    /// </summary>
    /// <seealso cref="SharedAnomalySystem.KsSetPulseFrequency"/>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField, Access(typeof(SharedAnomalySystem))]
    public float PulseFrequencyMultiplier = 1f;

    [AutoNetworkedField]
    public float DecayBuffer = 1f;

    [AutoNetworkedField]
    public float PulsePowerMultiplier = 1f;
    #endregion

    #region Server bookkeeping
    /// <summary>
    /// Seconds since the atmosphere was last checked.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public float Accumulator;

    /// <summary>
    /// The scaling factors last networked, or -1 for none.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public float LastSentPrimaryScaling = -1f;

    [ViewVariables(VVAccess.ReadOnly)]
    public float LastSentSecondaryScaling = -1f;
    #endregion
}
