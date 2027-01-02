using Content.Shared._KS14.Fluidmos.Serialization;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Fluidmos;

/// <summary>
///     Reagents carried inside a <see cref="Content.Shared.Atmos.GasMixture"/>, as solid, liquid and (unlinked) vapor.
/// </summary>
/// <remarks>
///     <para>
///         The linear operations (split, merge, scale) need no prototypes. The phase totals are kept exact by
///             <see cref="KsFluidReagentTable"/> on every mutation.
///     </para>
///     <para>
///         The heat capacity needs each reagent's properties, so it is cached against the table's version and refreshed
///             through <see cref="GetHeatCapacity"/>, which takes the property table. Merges and scales carry the cache
///             across when both sides have one.
///     </para>
///     <para>
///         Solids never move with <see cref="RemoveRatio"/>: a pump drawing from a slurry takes the liquid and leaves
///             the ice. They do split with <see cref="Add"/> at a fraction, which is how a dividing pipe net shares them.
///     </para>
/// </remarks>
[Serializable, NetSerializable, DataDefinition]
public sealed partial class KsFluidMixture : IEquatable<KsFluidMixture>
{
    [DataField(customTypeSerializer: typeof(KsFluidReagentsSerializer))]
    public KsFluidReagentTable Reagents { get; private set; }

    /// <summary>
    ///     Unscaled J/K of everything in the mixture, valid while <see cref="_heatCapacityVersion"/> matches the table.
    /// </summary>
    private float _heatCapacity;

    private int _heatCapacityVersion = -1;

    /// <summary>
    ///     <see cref="KsFluidmosPropertiesSystem.Version"/> of the properties <see cref="_heatCapacity"/> was worked out from.
    /// </summary>
    private int _heatCapacityPropertiesVersion = -1;

    /// <summary>
    ///     The table's version when the last phase step finished.
    /// </summary>
    private int _phaseVersion = -1;

    /// <summary>
    ///     <see cref="KsFluidmosPropertiesSystem.Version"/> when the last phase step finished.
    /// </summary>
    private int _phasePropertiesVersion = -1;

    /// <summary>
    ///     Temperature at the last phase step, for skipping quiescent mixtures.
    /// </summary>
    [ViewVariables]
    public float LastTemperature = float.NaN;

    /// <summary>
    ///     Pressure at the last phase step, for skipping quiescent mixtures.
    /// </summary>
    [ViewVariables]
    public float LastPressure = float.NaN;

    /// <summary>
    ///     Whether the last phase step changed next to nothing, so an unchanged mixture can skip the next one.
    /// </summary>
    [ViewVariables]
    public bool PhaseSettled;

    /// <summary>
    ///     When the last phase step ran, for its time step.
    /// </summary>
    [ViewVariables]
    public TimeSpan? LastPhaseTime;

    public KsFluidMixture() : this(new KsFluidReagentTable())
    {
    }

    public KsFluidMixture(int capacity) : this(new KsFluidReagentTable(capacity))
    {
    }

    private KsFluidMixture(KsFluidReagentTable reagents)
    {
        Reagents = reagents;
    }

    /// <summary>
    ///     Whether reagents have entered, left or changed phase since the last phase step finished, or their properties have
    ///         been reloaded.
    /// </summary>
    public bool NeedsPhaseStep(KsFluidmosPropertiesSystem propertiesSystem)
    {
        return Reagents.Version != _phaseVersion || propertiesSystem.Version != _phasePropertiesVersion;
    }

    [ViewVariables]
    public float LiquidUnits => Reagents.LiquidTotal;

    [ViewVariables]
    public float SolidUnits => Reagents.SolidTotal;

    /// <summary>
    ///     Liquid and solid together: everything that takes up volume.
    /// </summary>
    [ViewVariables]
    public float CondensedUnits => Reagents.LiquidTotal + Reagents.SolidTotal;

    /// <summary>
    ///     Moles of unlinked vapor. Linked vapor is in the gas mixture's moles instead.
    /// </summary>
    [ViewVariables]
    public float VaporMoles => Reagents.VaporTotal;

    [ViewVariables]
    public bool IsEmpty => Reagents.Count == 0;

    public int Count => Reagents.Count;

    /// <summary>
    ///     Records that a phase step has just finished, so <see cref="NeedsPhaseStep"/> reads false until the next
    ///         change.
    /// </summary>
    public void MarkPhaseStepped(KsFluidmosPropertiesSystem propertiesSystem)
    {
        _phaseVersion = Reagents.Version;
        _phasePropertiesVersion = propertiesSystem.Version;
    }

    /// <summary>
    ///     Unscaled heat capacity, in J/K, of its unlinked vapor alone: what compresses, along with the gas.
    /// </summary>
    public float GetVaporHeatCapacity(KsFluidmosPropertiesSystem propertiesSystem)
    {
        if (VaporMoles == 0f)
            return 0f;

        var heatCapacity = 0f;
        foreach (var (key, amount) in Reagents)
        {
            if (amount.Vapor > 0f && propertiesSystem.TryGetProperties(key.Prototype, out var properties))
                heatCapacity += VaporHeatCapacity(amount, properties);
        }

        return heatCapacity;
    }

    private static float VaporHeatCapacity(in KsFluidAmount amount, KsFluidReagentProperties properties)
    {
        return amount.Vapor / properties.MolesPerUnit * properties.VaporHeatCapacityPerUnit;
    }

    /// <summary>
    ///     Unscaled heat capacity, in J/K, of everything in the mixture.
    /// </summary>
    public float GetHeatCapacity(KsFluidmosPropertiesSystem propertiesSystem)
    {
        if (HasHeatCapacity && _heatCapacityPropertiesVersion == propertiesSystem.Version)
            return _heatCapacity;

        var heatCapacity = 0f;
        foreach (var (key, amount) in Reagents)
        {
            if (!propertiesSystem.TryGetProperties(key.Prototype, out var properties))
            {
                heatCapacity += amount.Solid + amount.Liquid;
                continue;
            }

            heatCapacity += (amount.Solid + amount.Liquid) * properties.SpecificHeat;
            if (amount.Vapor > 0f)
                heatCapacity += VaporHeatCapacity(amount, properties);
        }

        SetHeatCapacity(heatCapacity, propertiesSystem.Version);
        return heatCapacity;
    }

    /// <summary>
    ///     Marks the cached heat capacity stale, after a change it cannot follow.
    /// </summary>
    public void InvalidateHeatCapacity()
    {
        _heatCapacityVersion = -1;
    }

    private bool HasHeatCapacity => _heatCapacityVersion == Reagents.Version;

    private void SetHeatCapacity(float heatCapacity, int propertiesVersion)
    {
        _heatCapacity = heatCapacity;
        _heatCapacityPropertiesVersion = propertiesVersion;
        _heatCapacityVersion = Reagents.Version;
    }

    public bool TryGetAmount(KsFluidReagentKey key, out KsFluidAmount amount)
    {
        return Reagents.TryGetAmount(key, out amount);
    }

    /// <summary>
    ///     Replaces one reagent's amounts, dropping it when they fall below the minimums.
    /// </summary>
    public void SetAmount(KsFluidReagentKey key, KsFluidAmount amount)
    {
        Reagents.Set(key, amount);
    }

    /// <summary>
    ///     Adds units of liquid of one reagent.
    /// </summary>
    public void AddLiquid(KsFluidReagentKey key, float units)
    {
        if (AddLiquidWithoutRecount(key, units))
            Reagents.Recount();
    }

    /// <summary>
    ///     <see cref="AddLiquid"/> for one of a run of them, the table being recounted after the last.
    /// </summary>
    /// <returns>Whether anything was written.</returns>
    private bool AddLiquidWithoutRecount(KsFluidReagentKey key, float units)
    {
        if (units <= 0f)
            return false;

        Reagents.TryGetAmount(key, out var amount);
        amount.Liquid += units;
        Reagents.SetWithoutRecount(key, amount);
        return true;
    }

    /// <summary>
    ///     Splits off <paramref name="ratio"/> of the liquid and vapor into a new mixture. Solids stay.
    /// </summary>
    /// <param name="includeLiquid">False takes vapor only, as a gas-only draw does.</param>
    public KsFluidMixture RemoveRatio(float ratio, bool includeLiquid = true)
    {
        return new KsFluidMixture(Reagents.Split(ratio, includeLiquid: includeLiquid, includeVapor: true));
    }

    /// <summary>
    ///     <see cref="RemoveRatio"/> into a mixture used over and over, whose own contents it replaces.
    /// </summary>
    public void RemoveRatioInto(KsFluidMixture removed, float ratio)
    {
        Reagents.SplitInto(removed.Reagents, ratio, includeLiquid: true, includeVapor: true);
    }

    /// <summary>
    ///     Splits off <paramref name="ratio"/> of the liquid only into a new mixture.
    /// </summary>
    public KsFluidMixture RemoveLiquidRatio(float ratio)
    {
        return new KsFluidMixture(Reagents.Split(ratio, includeLiquid: true, includeVapor: false));
    }

    /// <summary>
    ///     Adds <paramref name="fraction"/> of every phase of <paramref name="other"/>, which is not modified.
    /// </summary>
    public void Add(KsFluidMixture other, float fraction = 1f)
    {
        if (fraction <= 0f || other.IsEmpty)
            return;

        var carryHeatCapacity = HasHeatCapacity && other.HasHeatCapacity &&
                                _heatCapacityPropertiesVersion == other._heatCapacityPropertiesVersion;
        var heatCapacity = _heatCapacity + other._heatCapacity * fraction;

        Reagents.AddScaled(other.Reagents, fraction);

        if (carryHeatCapacity)
            SetHeatCapacity(heatCapacity, _heatCapacityPropertiesVersion);
    }

    /// <summary>
    ///     Scales every phase, solids included, as deleting part of a pipe net does.
    /// </summary>
    public void Multiply(float multiplier)
    {
        var carryHeatCapacity = HasHeatCapacity;
        var heatCapacity = _heatCapacity * MathF.Max(multiplier, 0f);

        Reagents.Scale(multiplier);

        if (carryHeatCapacity)
            SetHeatCapacity(heatCapacity, _heatCapacityPropertiesVersion);
    }

    public void Clear()
    {
        Reagents.Clear();
        SetHeatCapacity(0f, _heatCapacityPropertiesVersion);
    }

    public void CopyFrom(KsFluidMixture other)
    {
        Reagents.CopyFrom(other.Reagents);

        if (other.HasHeatCapacity)
            SetHeatCapacity(other._heatCapacity, other._heatCapacityPropertiesVersion);
    }

    public KsFluidMixture Clone()
    {
        var clone = new KsFluidMixture(Math.Max(Reagents.Count, 1));
        clone.CopyFrom(this);
        return clone;
    }

    public bool Equals(KsFluidMixture? other)
    {
        if (ReferenceEquals(this, other))
            return true;

        return other != null && Reagents.ContentEquals(other.Reagents);
    }

    public override bool Equals(object? obj)
    {
        return obj is KsFluidMixture other && Equals(other);
    }

    public override int GetHashCode()
    {
        // Order-independent, as ContentEquals is. The totals can't go in: they're float sums, so they depend on the order.
        var hash = Reagents.Count;
        for (var i = 0; i < Reagents.Count; i++)
        {
            hash ^= Reagents.GetKey(i).Prototype.GetHashCode();
        }

        return hash;
    }
}
