using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using Content.Shared._KS14.Atmos;
using Content.Shared._KS14.Fluidmos.Mixing;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Prototypes;
using Content.Shared.Chemistry.Reagent;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Fluidmos;

/// <summary>
///     Resolves every reagent's Fluidmos properties once, into a table the phase step and the mixture caches read without
///         touching the prototype manager. Rebuilt whenever reagents or gases are reloaded.
/// </summary>
public sealed partial class KsFluidmosPropertiesSystem : EntitySystem
{
    /// <summary>
    ///     By id. Frozen and by string, as it is read many times for every tile and pipe holding fluid.
    /// </summary>
    private FrozenDictionary<string, KsFluidReagentProperties> _properties = FrozenDictionary<string, KsFluidReagentProperties>.Empty;

    /// <summary>
    ///     The reagent linked to each gas, indexed by gas, or null.
    /// </summary>
    public KsFluidReagentProperties?[] ByGas { get; private set; } = new KsFluidReagentProperties?[Atmospherics.TotalNumberOfGases];

    /// <summary>
    ///     Bumped by every rebuild, so that whatever was worked out from the properties can tell it is stale.
    /// </summary>
    public int Version { get; private set; }

    public override void Initialize()
    {
        base.Initialize();

        Rebuild();
    }

    [SubscribeLocalEvent]
    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (args.WasModified<ReagentPrototype>() ||
            args.WasModified<GasPrototype>() ||
            args.WasModified<KsFluidMixingFamilyPrototype>() ||
            args.WasModified<KsFluidPairInteractionPrototype>())
            Rebuild();
    }

    public bool TryGetProperties(ProtoId<ReagentPrototype> reagent, [NotNullWhen(true)] out KsFluidReagentProperties? properties)
    {
        return _properties.TryGetValue(reagent.Id, out properties);
    }

    /// <summary>
    ///     Moles of vapor per unit of the reagent, falling back to <see cref="KsFluidmos.DefaultMolarMass"/> for one with no
    ///         properties.
    /// </summary>
    public float GetMolesPerUnit(ProtoId<ReagentPrototype> reagent)
    {
        return TryGetProperties(reagent, out var properties)
            ? properties.MolesPerUnit
            : KsPhaseMath.MolesPerUnit(KsFluidmos.DefaultMolarMass);
    }

    /// <summary>
    ///     The reagent a mixture holds the most of in one form, or null if it holds none in it.
    /// </summary>
    public KsFluidReagentProperties? GetMainReagent(GasMixture mixture, KsReagentForm form)
    {
        KsFluidReagentProperties? main = null;
        var mainAmount = 0f;

        if (form == KsReagentForm.LinkedGas)
        {
            var byGas = ByGas;
            for (var gas = 0; gas < byGas.Length; gas++)
            {
                var moles = mixture.GetMoles(gas);
                if (byGas[gas] is not { } gasProperties || moles <= mainAmount)
                    continue;

                main = gasProperties;
                mainAmount = moles;
            }

            return main;
        }

        if (mixture.Fluid is not { } fluid)
            return null;

        foreach (var (key, amount) in fluid.Reagents)
        {
            var held = form == KsReagentForm.Liquid ? amount.Liquid : amount.Vapor;
            if (held <= mainAmount || !TryGetProperties(key.Prototype, out var properties))
                continue;

            main = properties;
            mainAmount = held;
        }

        return main;
    }

    private void Rebuild()
    {
        var properties = new Dictionary<string, KsFluidReagentProperties>();
        var byGas = new KsFluidReagentProperties?[Atmospherics.TotalNumberOfGases];
        var familyIndices = RebuildMixing();

        foreach (var reagentPrototype in ProtoMan.EnumeratePrototypes<ReagentPrototype>())
        {
            var entry = Build(reagentPrototype, familyIndices);
            properties[reagentPrototype.ID] = entry;

            if (!entry.Linked)
                continue;

            if (byGas[entry.GasIndex] is { } existing)
            {
                Log.Error($"Gas {(Gas)entry.GasIndex} is linked from both {existing.Id} and {entry.Id}; keeping {existing.Id}.");
                continue;
            }

            byGas[entry.GasIndex] = entry;
        }

        _properties = properties.ToFrozenDictionary();
        ByGas = byGas;
        Version++;
    }

    private KsFluidReagentProperties Build(ReagentPrototype reagentPrototype, Dictionary<string, int> familyIndices)
    {
        var data = reagentPrototype.Fluidmos;
        var specificHeat = reagentPrototype.SpecificHeat;
        var gasPrototype = ResolveGas(reagentPrototype, out var gasIndex);

        var molarMass = gasPrototype?.MolarMass ?? data?.MolarMass ?? KsFluidmos.DefaultMolarMass;
        var molesPerUnit = data?.MolesPerUnit ?? KsPhaseMath.MolesPerUnit(molarMass);
        var vaporizationEntropy = data?.VaporizationEntropy ?? KsFluidmos.DefaultVaporizationEntropy;
        var vaporHeatCapacityPerUnit = gasPrototype != null ? molesPerUnit * gasPrototype.MolarHeatCapacity : specificHeat;

        var boilingPoint = reagentPrototype.BoilingPoint ?? 0f;
        var latentHeat = ResolveLatentHeat(boilingPoint, specificHeat, vaporizationEntropy, molesPerUnit, vaporHeatCapacityPerUnit);
        var isVolatile = ResolveVolatile(reagentPrototype, boilingPoint);

        var meltingPoint = reagentPrototype.MeltingPoint ?? 0f;
        var freezable = reagentPrototype.MeltingPoint != null && meltingPoint > 0f;

        var mixingFamily = -1;
        if (data?.MixingFamily is { } family && !familyIndices.TryGetValue(family, out mixingFamily))
            mixingFamily = -1;

        var criticalTemperature = float.PositiveInfinity;
        if (gasPrototype is { KsVanDerWaalsA: { } a, KsVanDerWaalsB: { } b } && b > 0f)
            criticalTemperature = KsThrottling.CriticalTemperature(a, b);

        return new KsFluidReagentProperties
        {
            Id = reagentPrototype.ID,
            SpecificHeat = specificHeat,
            MolarMass = molarMass,
            MolesPerUnit = molesPerUnit,
            VaporHeatCapacityPerUnit = vaporHeatCapacityPerUnit,
            Volatile = isVolatile,
            BoilingPoint = boilingPoint,
            VaporizationEntropy = vaporizationEntropy,
            LatentHeat = data?.LatentHeat ?? latentHeat,
            MinActiveTemperature = isVolatile ? KsPhaseMath.MinActiveTemperature(vaporizationEntropy, boilingPoint) : float.PositiveInfinity,
            Freezable = freezable,
            MeltingPoint = meltingPoint,
            FusionHeat = data?.FusionHeat ?? KsPhaseMath.DefaultFusionHeat(meltingPoint, specificHeat),
            FusionEntropy = data?.FusionEntropy ?? KsFluidmos.DefaultFusionEntropy,
            GasIndex = gasIndex,
            CriticalTemperature = criticalTemperature,
            InverseSqrtTwoPiMR = KsPhaseMath.InverseSqrtTwoPiMR(molarMass),
            Color = reagentPrototype.SubstanceColor,
            MixingFamily = mixingFamily,
            HasInteractions = mixingFamily >= 0 || _pairedReagents.Contains(reagentPrototype.ID),
            InNamedPair = _pairedReagents.Contains(reagentPrototype.ID),
            SupercriticalAffinity = MathF.Max(data?.SupercriticalAffinity ?? 1f, 0f),
            VaporTouchRate = Math.Clamp(data?.VaporTouchRate ?? 0f, 0f, 1f),
            ExplosivePower = reagentPrototype.KsExplosivePower,
            CookOffTemperature = reagentPrototype.KsCookOffTemperature,
        };
    }

    /// <summary>
    ///     The prototype of the gas a reagent links to, and that gas's index, or null and -1 for an unlinked one.
    /// </summary>
    private GasPrototype? ResolveGas(ReagentPrototype reagentPrototype, out int gasIndex)
    {
        gasIndex = -1;
        GasPrototype? gasPrototype = null;
        var data = reagentPrototype.Fluidmos;

        if (data?.Gas is { } gas)
        {
            if (ProtoMan.TryIndex<GasPrototype>(gas.ToString(), out gasPrototype))
                gasIndex = (int)gas;
            else
                Log.Error($"Reagent {reagentPrototype.ID} links to gas {gas}, which has no prototype.");
        }

        if (gasPrototype != null && data?.MolarMass != null)
            Log.Error($"Reagent {reagentPrototype.ID} is linked to {gasPrototype.ID} and sets its own molar mass; the gas's is used.");

        return gasPrototype;
    }

    /// <summary>
    ///     The latent heat of a reagent that sets none: the default for its boiling point, within what its vapor-pressure
    ///         curve leaves room for.
    /// </summary>
    private static float ResolveLatentHeat(float boilingPoint, float specificHeat, float vaporizationEntropy, float molesPerUnit,
        float vaporHeatCapacityPerUnit)
    {
        var latentHeat = KsPhaseMath.DefaultLatentHeat(boilingPoint, specificHeat);
        var maximumLatentHeat = KsPhaseMath.MaximumLatentHeat(vaporizationEntropy, boilingPoint, molesPerUnit, vaporHeatCapacityPerUnit - specificHeat);

        // A gas with too much heat capacity for any room under the curve keeps the default, which KsLatentHeatLimitTests
        //     fails on. Capped, it would go negative, and the reagent would silently never boil.
        return maximumLatentHeat > 0f ? MathF.Min(latentHeat, maximumLatentHeat) : latentHeat;
    }

    private bool ResolveVolatile(ReagentPrototype reagentPrototype, float boilingPoint)
    {
        var isVolatile = reagentPrototype.BoilingPoint != null && boilingPoint < KsFluidmos.NonVolatileBoilingPoint;
        if (isVolatile && boilingPoint <= 0f)
        {
            Log.Error($"Reagent {reagentPrototype.ID} has a non-positive boiling point {boilingPoint} K; treating it as non-volatile.");
            return false;
        }

        return isVolatile;
    }
}

/// <summary>
///     A form <see cref="KsFluidmosPropertiesSystem.GetMainReagent"/> measures reagents in.
/// </summary>
public enum KsReagentForm : byte
{
    /// <summary>
    ///     By units of liquid.
    /// </summary>
    Liquid,

    /// <summary>
    ///     By moles of unlinked vapor, which no gas stands for.
    /// </summary>
    Vapor,

    /// <summary>
    ///     By moles of the gas linked to it.
    /// </summary>
    LinkedGas,
}
