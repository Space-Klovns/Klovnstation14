using System.Diagnostics.CodeAnalysis;
using Content.Server.Anomaly;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._KS14.Anomaly.Components;
using Content.Shared._KS14.Anomaly.Prototypes;
using Content.Shared.Anomaly.Components;
using Content.Shared.Atmos;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Anomaly.Systems;

/// <summary>
///     Lets the two gases there are most of around an anomaly change how it behaves
///         (<see cref="AnomalyGasEffectPrototype"/>), and has it use them up. Nitrogen doesn't count.
/// </summary>
public sealed partial class KsAnomalyGasConsumptionSystem : EntitySystem
{
    /// <summary>
    ///     How far a gas's scaling has to move before clients are told.
    /// </summary>
    private const float NetworkedScalingChange = 0.1f;

    [Dependency] private AnomalyScannerSystem _anomalyScannerSystem = default!;
    [Dependency] private AnomalySystem _anomalySystem = default!;
    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;

    private readonly Dictionary<Gas, AnomalyGasEffectPrototype> _gasEffects = new();
    private readonly Gas[] _gases = Enum.GetValues<Gas>();

    /// <param name="Scaling">How strongly the gas acts, from 0 to 1, by its partial pressure.</param>
    /// <param name="Effect">What the gas does, or null if it does nothing or there is too little of it.</param>
    private readonly record struct GasInfluence(Gas Gas, float Scaling, AnomalyGasEffectPrototype? Effect);

    /// <summary>
    ///     What the gases do together. The deltas are per second; the bonuses are what is added to a multiplier of 1.
    /// </summary>
    private readonly record struct GasModifiers(
        float StabilityDelta,
        float SeverityDelta,
        float HealthDelta,
        float PointBonus,
        float PulseFrequencyBonus,
        float DecayBufferBonus,
        float PulsePowerBonus)
    {
        /// <summary>
        ///     These, with <paramref name="effect"/> added at <paramref name="strength"/>.
        /// </summary>
        public GasModifiers With(AnomalyGasEffectPrototype effect, float strength)
        {
            return new GasModifiers(
                StabilityDelta + effect.StabilityModifier * strength,
                SeverityDelta + effect.SeverityModifier * strength,
                HealthDelta + effect.HealthModifier * strength,
                PointBonus + (effect.PointMultiplier - 1f) * strength,
                PulseFrequencyBonus + (effect.PulseFrequencyMultiplier - 1f) * strength,
                DecayBufferBonus + (effect.DecayBuffer - 1f) * strength,
                PulsePowerBonus + (effect.PulsePowerMultiplier - 1f) * strength);
        }
    }

    public override void Initialize()
    {
        base.Initialize();

        UpdatesAfter.Add(typeof(AnomalySystem));
        CacheGasEffects();
    }

    [SubscribeLocalEvent]
    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (args.WasModified<AnomalyGasEffectPrototype>())
            CacheGasEffects();
    }

    private void CacheGasEffects()
    {
        _gasEffects.Clear();
        foreach (var effectPrototype in ProtoMan.EnumeratePrototypes<AnomalyGasEffectPrototype>())
            _gasEffects[effectPrototype.Gas] = effectPrototype;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<AnomalyGasConsumerComponent, AnomalyComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var consumerComponent, out var anomalyComponent, out var transformComponent))
        {
            consumerComponent.Accumulator += frameTime;
            var interval = Math.Clamp((float)consumerComponent.UpdateInterval.TotalSeconds, 0.5f, 2.0f);
            if (consumerComponent.Accumulator < interval)
                continue;

            var elapsed = consumerComponent.Accumulator;
            consumerComponent.Accumulator = 0f;

            if (transformComponent.GridUid == null ||
                _atmosphereSystem.GetContainingMixture(uid, ignoreExposed: false, excite: true) is not { TotalMoles: > 0f } mixture ||
                !TryGetInfluences(consumerComponent, mixture, out var primary, out var primaryEffect, out var secondary))
            {
                ResetGasState((uid, consumerComponent, anomalyComponent));
                continue;
            }

            var modifiers = default(GasModifiers).With(primaryEffect, primary.Scaling);
            if (secondary?.Effect is { } secondaryEffect)
                modifiers = modifiers.With(secondaryEffect, secondary.Value.Scaling * consumerComponent.SecondaryGasPenalty);

            ApplyModifiers((uid, consumerComponent, anomalyComponent), modifiers, elapsed);
            ConsumeGas(consumerComponent, mixture, primary, elapsed);
            if (secondary is { } secondaryInfluence)
                ConsumeGas(consumerComponent, mixture, secondaryInfluence, elapsed);

            UpdateNetworkedGases((uid, consumerComponent), primary, secondary);
        }
    }

    /// <summary>
    ///     How the two gases there are most of act on an anomaly.
    /// </summary>
    /// <returns>False if the main gas does nothing, in which case the other one does nothing either.</returns>
    private bool TryGetInfluences(AnomalyGasConsumerComponent consumerComponent,
        GasMixture mixture,
        out GasInfluence primary,
        [NotNullWhen(true)] out AnomalyGasEffectPrototype? primaryEffect,
        out GasInfluence? secondary)
    {
        primary = default;
        primaryEffect = null;
        secondary = null;

        var (primaryGas, secondaryGas) = GetDominantGases(mixture);
        if (primaryGas == null)
            return false;

        primary = GetInfluence(consumerComponent, mixture, primaryGas.Value);
        primaryEffect = primary.Effect;
        if (primaryEffect == null)
            return false;

        if (secondaryGas != null)
            secondary = GetInfluence(consumerComponent, mixture, secondaryGas.Value);

        return true;
    }

    private (Gas? Primary, Gas? Secondary) GetDominantGases(GasMixture mixture)
    {
        Gas? primaryGas = null;
        Gas? secondaryGas = null;
        var primaryMoles = 0f;
        var secondaryMoles = 0f;

        foreach (var gas in _gases)
        {
            if (gas == Gas.Nitrogen)
                continue;

            var moles = mixture.GetMoles(gas);
            if (moles > primaryMoles)
            {
                (secondaryGas, secondaryMoles) = (primaryGas, primaryMoles);
                (primaryGas, primaryMoles) = (gas, moles);
            }
            else if (moles > secondaryMoles)
            {
                (secondaryGas, secondaryMoles) = (gas, moles);
            }
        }

        return (primaryGas, secondaryGas);
    }

    private GasInfluence GetInfluence(AnomalyGasConsumerComponent consumerComponent, GasMixture mixture, Gas gas)
    {
        var partialPressure = mixture.Pressure * (mixture.GetMoles(gas) / mixture.TotalMoles);
        if (partialPressure < consumerComponent.MinPressureThreshold || !_gasEffects.TryGetValue(gas, out var effect))
            return new GasInfluence(gas, 0f, null);

        var scaling = (partialPressure - consumerComponent.MinPressureThreshold) /
                      (consumerComponent.MaxPressureCap - consumerComponent.MinPressureThreshold);
        return new GasInfluence(gas, Math.Clamp(scaling, 0f, 1f), effect);
    }

    private void ApplyModifiers(Entity<AnomalyGasConsumerComponent, AnomalyComponent> anomaly, GasModifiers modifiers, float elapsed)
    {
        // Before the changes below, which have scanners show when the next pulse is.
        _anomalySystem.KsSetPulseFrequency(anomaly, 1f + modifiers.PulseFrequencyBonus);

        if (modifiers.StabilityDelta != 0f)
            _anomalySystem.ChangeAnomalyStability(anomaly.Owner, modifiers.StabilityDelta * elapsed, anomaly.Comp2);
        if (modifiers.SeverityDelta != 0f)
            _anomalySystem.ChangeAnomalySeverity(anomaly.Owner, modifiers.SeverityDelta * elapsed, anomaly.Comp2);
        if (modifiers.HealthDelta != 0f)
            _anomalySystem.ChangeAnomalyHealth(anomaly.Owner, modifiers.HealthDelta * elapsed, anomaly.Comp2);

        var consumerComponent = anomaly.Comp1;
        consumerComponent.PointMultiplier = 1f + modifiers.PointBonus;
        consumerComponent.DecayBuffer = 1f + modifiers.DecayBufferBonus;
        consumerComponent.PulsePowerMultiplier = 1f + modifiers.PulsePowerBonus;
    }

    private static void ConsumeGas(AnomalyGasConsumerComponent consumerComponent, GasMixture mixture, GasInfluence influence, float elapsed)
    {
        if (influence.Scaling > 0f)
            mixture.AdjustMoles(influence.Gas, -(consumerComponent.ConsumptionRate * influence.Scaling * elapsed));
    }

    /// <summary>
    ///     Tells clients which gases act on the anomaly and how strongly, once that has changed enough to matter.
    /// </summary>
    private void UpdateNetworkedGases(Entity<AnomalyGasConsumerComponent> consumer, GasInfluence primary, GasInfluence? secondary)
    {
        var secondaryScaling = secondary?.Scaling ?? 0f;

        if (consumer.Comp.PrimaryGas == primary.Gas &&
            consumer.Comp.SecondaryGas == secondary?.Gas &&
            Math.Abs(primary.Scaling - consumer.Comp.LastSentPrimaryScaling) < NetworkedScalingChange &&
            Math.Abs(secondaryScaling - consumer.Comp.LastSentSecondaryScaling) < NetworkedScalingChange)
            return;

        consumer.Comp.PrimaryGas = primary.Gas;
        consumer.Comp.SecondaryGas = secondary?.Gas;
        consumer.Comp.PrimaryScalingFactor = primary.Scaling;
        consumer.Comp.SecondaryScalingFactor = secondaryScaling;
        consumer.Comp.LastSentPrimaryScaling = primary.Scaling;
        consumer.Comp.LastSentSecondaryScaling = secondaryScaling;
        Dirty(consumer);
        _anomalyScannerSystem.KsUpdateScannersOf(consumer.Owner);
    }

    /// <summary>
    ///     Puts the anomaly back to how it is with no gas acting on it.
    /// </summary>
    private void ResetGasState(Entity<AnomalyGasConsumerComponent, AnomalyComponent> anomaly)
    {
        var consumerComponent = anomaly.Comp1;
        if (consumerComponent.PrimaryGas == null && consumerComponent.LastSentPrimaryScaling == -1f)
            return;

        consumerComponent.PrimaryGas = null;
        consumerComponent.SecondaryGas = null;
        consumerComponent.PrimaryScalingFactor = 0f;
        consumerComponent.SecondaryScalingFactor = 0f;
        consumerComponent.LastSentPrimaryScaling = -1f;
        consumerComponent.LastSentSecondaryScaling = -1f;
        consumerComponent.PointMultiplier = 1f;
        consumerComponent.DecayBuffer = 1f;
        consumerComponent.PulsePowerMultiplier = 1f;
        _anomalySystem.KsSetPulseFrequency(anomaly, 1f);
        Dirty(anomaly.Owner, consumerComponent);
        _anomalyScannerSystem.KsUpdateScannersOf(anomaly.Owner);
    }
}
