using System.Collections.Frozen;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._KS14.Fluidmos;
using Content.Shared._KS14.Fluidmos.Reactions;
using Content.Shared.Atmos;
using Content.Shared.Chemistry.Reagent;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Fluidmos.Reactions;

/// <summary>
///     Runs <see cref="KsFluidReactionPrototype"/>s inside fluid-capable mixtures, called from the phase step just before
///         it moves reagents between phases, so whatever a reaction makes settles into its phase on the same tick.
/// </summary>
/// <remarks>
///     <para>
///         Cheap on a net with nothing to do: the candidate reactions are cached on the mixture against the reagents it
///             holds, a mixture colder than every candidate's minimum returns after one comparison, and the rest step at
///             most once per <see cref="StepInterval"/>.
///     </para>
///     <para>
///         Energy is conserved as the phase step keeps it: every reagent's energy is its heat capacity times the
///             temperature, plus the heat of fusion while liquid, plus the latent heat as well while vapor. So a
///             reaction that turns liquid into vapor pays to boil it, and its <see cref="KsFluidReactionPrototype.Enthalpy"/>
///             is only the chemistry.
///     </para>
/// </remarks>
public sealed partial class KsFluidReactionSystem : EntitySystem
{
    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;
    [Dependency] private KsFluidmosPropertiesSystem _propertiesSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;

    /// <summary>
    ///     Least time between two reaction steps of one mixture.
    /// </summary>
    public static readonly TimeSpan StepInterval = TimeSpan.FromSeconds(0.5);

    /// <summary>
    ///     Longest time step a single reaction step takes, however long the mixture went unprocessed.
    /// </summary>
    private const float MaxStepSeconds = 2f;

    /// <summary>
    ///     Time step for a mixture's first reaction step, which has no previous one to measure from.
    /// </summary>
    private const float FirstStepSeconds = 0.5f;

    /// <summary>
    ///     The most, in kelvin, one reaction's step may change a mixture's temperature by, so a runaway heats over several
    ///         ticks rather than in one jump.
    /// </summary>
    public const float MaxReactionDeltaT = 20f;

    /// <summary>
    ///     Reaction units below which a step is not worth making.
    /// </summary>
    private const float MinExtent = 0.0001f;

    private FrozenDictionary<ProtoId<ReagentPrototype>, KsFluidReactionPrototype[]> _byReactant =
        FrozenDictionary<ProtoId<ReagentPrototype>, KsFluidReactionPrototype[]>.Empty;

    private FrozenDictionary<ProtoId<KsFluidCatalystPrototype>, KsFluidReactionPrototype[]> _byCatalyst =
        FrozenDictionary<ProtoId<KsFluidCatalystPrototype>, KsFluidReactionPrototype[]>.Empty;

    private readonly HashSet<KsFluidReactionPrototype> _candidateScratch = new();

    /// <summary>
    ///     Which build of the index a mixture's cached candidates came from, as those hold prototype instances that a
    ///         reload replaces.
    /// </summary>
    private int _indexVersion;

    public override void Initialize()
    {
        base.Initialize();

        RebuildIndex();
    }

    [SubscribeLocalEvent]
    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (args.WasModified<KsFluidReactionPrototype>())
            RebuildIndex();
    }

    private void RebuildIndex()
    {
        _indexVersion++;
        var byReactant = new Dictionary<ProtoId<ReagentPrototype>, List<KsFluidReactionPrototype>>();
        var byCatalyst = new Dictionary<ProtoId<KsFluidCatalystPrototype>, List<KsFluidReactionPrototype>>();
        foreach (var reaction in ProtoMan.EnumeratePrototypes<KsFluidReactionPrototype>())
        {
            // Catalysed reactions run only from their reactor, never on their own.
            if (reaction.Catalyst is { } catalyst)
            {
                if (!byCatalyst.TryGetValue(catalyst, out var catalysed))
                    byCatalyst[catalyst] = catalysed = new List<KsFluidReactionPrototype>();

                catalysed.Add(reaction);
                continue;
            }

            foreach (var reactant in reaction.Reactants.Keys)
            {
                if (!byReactant.TryGetValue(reactant, out var list))
                    byReactant[reactant] = list = new List<KsFluidReactionPrototype>();

                list.Add(reaction);
            }
        }

        _byReactant = byReactant.ToFrozenDictionary(pair => pair.Key, pair => pair.Value.ToArray());
        _byCatalyst = byCatalyst.ToFrozenDictionary(pair => pair.Key, pair => pair.Value.ToArray());
    }

    /// <summary>
    ///     Runs every reaction <paramref name="catalyst"/> catalyses on <paramref name="mixture"/>, for a catalytic
    ///         reactor in its net.
    /// </summary>
    /// <param name="deltaTime">
    ///     Seconds of reaction, already scaled by how much of the net the bed fills and its activity.
    /// </param>
    /// <returns>Whether any of them got anywhere.</returns>
    public bool ReactCatalysed(GasMixture mixture, ProtoId<KsFluidCatalystPrototype> catalyst, float deltaTime)
    {
        if (deltaTime <= 0f || mixture.Fluid is not { IsEmpty: false } fluid || !_byCatalyst.TryGetValue(catalyst, out var reactions))
            return false;

        var reacted = false;
        foreach (var reaction in reactions)
        {
            reacted |= Step(mixture, fluid, reaction, deltaTime);
        }

        return reacted;
    }

    /// <summary>
    ///     Takes <paramref name="units"/> of a reagent from every phase in proportion, its linked gas included.
    /// </summary>
    public void RemoveUnits(GasMixture mixture, KsFluidMixture fluid, ProtoId<ReagentPrototype> reagent, float units)
    {
        if (units > 0f && _propertiesSystem.TryGetProperties(reagent, out var properties))
            KsFluidReactionPhases.Consume(mixture, fluid, properties, KsFluidReactionPhase.Any, units);
    }

    /// <summary>
    ///     One reaction step for <paramref name="mixture"/>, whose fluid is <paramref name="fluid"/>.
    /// </summary>
    public void React(GasMixture mixture, KsFluidMixture fluid, IGasMixtureHolder? holder)
    {
        if (fluid.ReactionCandidatesStale(_indexVersion))
            RefreshCandidates(fluid);

        if (fluid.ReactionCandidates.Length == 0 || mixture.Temperature < fluid.ReactionFloorTemperature)
        {
            fluid.LastReactionTime = null;
            return;
        }

        var now = _gameTiming.CurTime;
        float deltaTime;
        if (fluid.LastReactionTime is { } lastTime)
        {
            if (now - lastTime < StepInterval)
                return;

            deltaTime = MathF.Min((float)(now - lastTime).TotalSeconds, MaxStepSeconds);
        }
        else
        {
            deltaTime = FirstStepSeconds;
        }

        fluid.LastReactionTime = now;

        foreach (var reaction in fluid.ReactionCandidates)
        {
            Step(mixture, fluid, reaction, deltaTime);
        }
    }

    private void RefreshCandidates(KsFluidMixture fluid)
    {
        _candidateScratch.Clear();
        for (var i = 0; i < fluid.Reagents.Count; i++)
        {
            if (!_byReactant.TryGetValue(fluid.Reagents.GetKey(i).Prototype, out var reactions))
                continue;

            foreach (var reaction in reactions)
            {
                _candidateScratch.Add(reaction);
            }
        }

        if (_candidateScratch.Count == 0)
        {
            fluid.SetReactionCandidates([], float.PositiveInfinity, _indexVersion);
            return;
        }

        var candidates = new KsFluidReactionPrototype[_candidateScratch.Count];
        _candidateScratch.CopyTo(candidates);
        // A stable order, so a mixture with several reactions steps them the same way every time.
        Array.Sort(candidates, (a, b) => string.CompareOrdinal(a.ID, b.ID));

        var floor = float.PositiveInfinity;
        foreach (var reaction in candidates)
        {
            floor = MathF.Min(floor, reaction.MinTemp);
        }

        fluid.SetReactionCandidates(candidates, floor, _indexVersion);
        _candidateScratch.Clear();
    }

    private bool Step(GasMixture mixture, KsFluidMixture fluid, KsFluidReactionPrototype reaction, float deltaTime)
    {
        var temperature = mixture.Temperature;
        if (!MeetsConditions(mixture, fluid, reaction, temperature) ||
            !TryPlanExtent(mixture, fluid, reaction, temperature, out var plan))
            return false;

        var rateConstant = reaction.Rate;
        if (reaction.ActivationTemperature != 0f)
        {
            var exponent = reaction.ActivationTemperature * (1f / reaction.ReferenceTemperature - 1f / temperature);
            rateConstant *= MathF.Exp(Math.Clamp(exponent, -50f, 20f));
        }

        var stepExtent = plan.Limit * (1f - MathF.Exp(-rateConstant * deltaTime));
        var extent = MathF.Min(stepExtent + fluid.DeferredExtent(reaction), plan.Limit);

        // The temperature moves by both the reaction's heat and what it does to the mixture's heat capacity.
        var temperatureDrive = MathF.Abs(plan.EnergyPerExtent + plan.HeatCapacityPerExtent * temperature) + MaxReactionDeltaT * MathF.Abs(plan.HeatCapacityPerExtent);
        var heatCapacity = _atmosphereSystem.GetHeatCapacity(mixture, applyScaling: false);
        if (temperatureDrive > 0f && heatCapacity > 0f)
            extent = MathF.Min(extent, heatCapacity * MaxReactionDeltaT / temperatureDrive);

        if (float.IsNaN(extent))
            return false;

        // Too little to leave a product that a table would keep: wait until there's enough, rather than lose it.
        if (extent < plan.LeastExtent)
        {
            fluid.SetDeferredExtent(reaction, extent);
            return stepExtent > MinExtent;
        }

        fluid.SetDeferredExtent(reaction, 0f);
        ApplyExtent(mixture, fluid, reaction, plan, extent, energy: heatCapacity * temperature - plan.EnergyPerExtent * extent, temperature);
        return true;
    }

    /// <summary>
    ///     Whether the mixture's temperature, catalyst and pressures let the reaction run.
    /// </summary>
    private bool MeetsConditions(GasMixture mixture, KsFluidMixture fluid, KsFluidReactionPrototype reaction, float temperature)
    {
        if (temperature < reaction.MinTemp || temperature > reaction.MaxTemp)
            return false;

        if (reaction.CatalystReagent is { } catalystReagent && TotalUnits(mixture, fluid, catalystReagent) < reaction.CatalystReagentUnits)
            return false;

        foreach (var (reagent, minimumPressure) in reaction.MinPartialPressure)
        {
            if (PartialPressure(mixture, fluid, reagent) < minimumPressure)
                return false;
        }

        return true;
    }

    /// <summary>
    ///     How many units of reaction the limiting reactant allows, the energy and heat capacity one unit of reaction
    ///         moves, phase changes included, and the fewest worth making.
    /// </summary>
    /// <returns>False if a reactant is missing, or a reagent has no properties.</returns>
    private bool TryPlanExtent(GasMixture mixture, KsFluidMixture fluid, KsFluidReactionPrototype reaction, float temperature,
        out ExtentPlan plan)
    {
        plan = default;
        var limit = float.PositiveInfinity;
        var energyPerExtent = reaction.Enthalpy;
        var heatCapacityPerExtent = 0f;
        var leastExtent = MinExtent;

        foreach (var (reagent, reactant) in reaction.Reactants)
        {
            if (!_propertiesSystem.TryGetProperties(reagent, out var properties))
                return false;

            var available = KsFluidReactionPhases.Available(mixture, fluid, properties, reactant.Phase);
            if (available.Total <= 0f)
                return false;

            limit = MathF.Min(limit, available.Total / reactant.Amount);
            energyPerExtent -= reactant.Amount * available.MeanEnergyOffset(properties);
            heatCapacityPerExtent -= reactant.Amount * available.MeanHeatCapacity(properties);
        }

        var pressure = mixture.Pressure;
        foreach (var (reagent, product) in reaction.Products)
        {
            if (!_propertiesSystem.TryGetProperties(reagent, out var properties))
                return false;

            var phase = KsFluidReactionPhases.ProductPhase(properties, product.Phase, temperature, pressure);
            energyPerExtent += product.Amount * KsFluidReactionPhases.EnergyOffset(properties, phase);
            heatCapacityPerExtent += product.Amount * KsFluidReactionPhases.HeatCapacity(properties, phase);
            leastExtent = MathF.Max(leastExtent, KsFluidReactionPhases.LeastExtentToKeep(fluid, properties, phase) / product.Amount);
        }

        plan = new ExtentPlan(limit, energyPerExtent, heatCapacityPerExtent, leastExtent, pressure);
        return true;
    }

    /// <summary>
    ///     Turns <paramref name="extent"/> units of reaction's reactants into its products, and sets the temperature that
    ///         leaves <paramref name="energy"/> in the mixture.
    /// </summary>
    private void ApplyExtent(GasMixture mixture, KsFluidMixture fluid, KsFluidReactionPrototype reaction, in ExtentPlan plan,
        float extent, float energy, float temperature)
    {
        foreach (var (reagent, reactant) in reaction.Reactants)
        {
            _propertiesSystem.TryGetProperties(reagent, out var properties);
            KsFluidReactionPhases.Consume(mixture, fluid, properties!, reactant.Phase, reactant.Amount * extent);
        }

        foreach (var (reagent, product) in reaction.Products)
        {
            _propertiesSystem.TryGetProperties(reagent, out var properties);
            var phase = KsFluidReactionPhases.ProductPhase(properties!, product.Phase, temperature, plan.Pressure);
            KsFluidReactionPhases.Produce(mixture, fluid, properties!, phase, product.Amount * extent);
        }

        var heatCapacityAfter = _atmosphereSystem.GetHeatCapacity(mixture, applyScaling: false);
        if (heatCapacityAfter > 0f)
            mixture.Temperature = MathF.Max(energy / heatCapacityAfter, Atmospherics.TCMB);
    }

    /// <summary>
    ///     Units of a reagent in every phase together, its linked gas included.
    /// </summary>
    public float TotalUnits(GasMixture mixture, KsFluidMixture fluid, ProtoId<ReagentPrototype> reagent)
    {
        if (!_propertiesSystem.TryGetProperties(reagent, out var properties))
            return 0f;

        return KsFluidReactionPhases.Available(mixture, fluid, properties, KsFluidReactionPhase.Any).Total;
    }

    /// <summary>
    ///     Partial pressure, in kPa, of a reagent's vapor in the mixture's free volume.
    /// </summary>
    public float PartialPressure(GasMixture mixture, KsFluidMixture fluid, ProtoId<ReagentPrototype> reagent)
    {
        if (!_propertiesSystem.TryGetProperties(reagent, out var properties))
            return 0f;

        var vaporMoles = KsFluidReactionPhases.Available(mixture, fluid, properties, KsFluidReactionPhase.Vapor).Vapor * properties.MolesPerUnit;
        return vaporMoles * Atmospherics.R * mixture.Temperature / mixture.FreeVolume;
    }

    /// <summary>
    ///     What one unit of a reaction would move in a mixture as it stands.
    /// </summary>
    /// <param name="Limit">Units of reaction the limiting reactant allows.</param>
    /// <param name="EnergyPerExtent">Joules one unit of reaction takes, phase changes included.</param>
    /// <param name="LeastExtent">Fewest units of reaction whose products the fluid would keep.</param>
    /// <param name="Pressure">The pressure that picks the products' phases.</param>
    private readonly record struct ExtentPlan(
        float Limit,
        float EnergyPerExtent,
        float HeatCapacityPerExtent,
        float LeastExtent,
        float Pressure);
}
