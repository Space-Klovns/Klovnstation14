using Content.Shared._KS14.PopupLocalization; // KS14: deferred popup localization
using Content.Server._Starlight.Plumbing.Components;
using Content.Server._Starlight.Plumbing.Nodes;
using Content.Server.Fluids.EntitySystems;
using Content.Server.NodeContainer.EntitySystems;
using Content.Server.Popups;
using Content.Server.Power.EntitySystems;
using Content.Server.UserInterface;
using Content.Shared._Starlight.Plumbing;
using Content.Shared._Starlight.Plumbing.Components;
using Content.Shared.Atmos;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reaction;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Content.Shared.Power;
using JetBrains.Annotations;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Prototypes;
using SharedAppearanceSystem = Robust.Shared.GameObjects.SharedAppearanceSystem;

namespace Content.Server._Starlight.Plumbing.EntitySystems;

/// <summary>
///     Handles plumbing reactor machine behavior: reactor pulls reagents into a buffer until they reach
///     target quantities, and then fully reacts the buffer and moves products to output container.
/// </summary>
[UsedImplicitly]
public sealed partial class PlumbingReactorSystem : EntitySystem
{
    [Dependency] private SharedSolutionContainerSystem _solutionSystem = default!;
    [Dependency] private ChemicalReactionSystem _reactionSystem = default!;
    [Dependency] private UserInterfaceSystem _ui = default!;
    [Dependency] private NodeContainerSystem _nodeContainer = default!;
    [Dependency] private PopupSystem _popup = default!;
    [Dependency] private PlumbingPullSystem _pullSystem = default!;
    [Dependency] private PowerReceiverSystem _power = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private PuddleSystem _puddle = default!;
    [Dependency] private Content.Shared._KS14.Chemistry.Separation.KsReagentSeparationSystem _ksReagentSeparationSystem = default!; // KS14

    /// <summary>
    ///     Temperature tolerance for considering target reached (in Kelvin).
    /// </summary>
    private const float TemperatureTolerance = 0.5f;

    /// <summary>
    ///     Minimum allowed target temperature (cosmic microwave background).
    /// </summary>
    private const float MinTemperature = Atmospherics.TCMB;

    /// <summary>
    ///     Maximum allowed target temperature.
    /// </summary>
    private const float MaxTemperature = 1000f;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PlumbingReactorComponent, PlumbingDeviceUpdateEvent>(OnReactorUpdate);
        SubscribeLocalEvent<PlumbingReactorComponent, PlumbingReactorToggleMessage>(OnToggle);
        SubscribeLocalEvent<PlumbingReactorComponent, PlumbingReactorSetTargetMessage>(OnSetTarget);
        SubscribeLocalEvent<PlumbingReactorComponent, PlumbingReactorRemoveTargetMessage>(OnRemoveTarget);
        SubscribeLocalEvent<PlumbingReactorComponent, PlumbingReactorClearTargetsMessage>(OnClearTargets);
        SubscribeLocalEvent<PlumbingReactorComponent, PlumbingReactorPurgeMessage>(OnPurge);
        SubscribeLocalEvent<PlumbingReactorComponent, PlumbingReactorSetMixingModeMessage>(OnSetMixingMode);
        SubscribeLocalEvent<PlumbingReactorComponent, PlumbingReactorSetTemperatureMessage>(OnSetTemperature);
        SubscribeLocalEvent<PlumbingReactorComponent, BoundUIOpenedEvent>(OnUIOpened);
    }

    private void OnReactorUpdate(Entity<PlumbingReactorComponent> ent, ref PlumbingDeviceUpdateEvent args)
    {
        if (!ent.Comp.Enabled)
            return;

        if (!_solutionSystem.TryGetSolution(ent.Owner, ent.Comp.BufferSolutionName, out var bufferEnt, out var buffer))
            return;

        if (!_solutionSystem.TryGetSolution(ent.Owner, ent.Comp.OutputSolutionName, out var outputEnt, out var output))
            return;

        if (output.AvailableVolume <= 0)
        {
            UpdateUI(ent);
            return;
        }

        if (ent.Comp.ReagentTargets.Count == 0)
        {
            UpdateUI(ent);
            return;
        }

        if (!_nodeContainer.TryGetNode<PlumbingNode>(ent.Owner, ent.Comp.InletName, out var inletNode))
            return;

        if (inletNode.PlumbingNet == null)
            return;

        var neededTargets = new Dictionary<string, FixedPoint2>();
        var allMet = true;

        foreach (var (reagentProtoId, targetAmount) in ent.Comp.ReagentTargets)
        {
            var reagentId = reagentProtoId.Id;
            var currentAmount = buffer.GetTotalPrototypeQuantity(reagentId); // KS14: GetReagentQuantity(new ReagentId(reagentId, null)) -> GetTotalPrototypeQuantity, as plumbing keeps reagent data
            var needed = targetAmount - currentAmount;
            if (needed > 0)
            {
                allMet = false;
                neededTargets[reagentId] = needed;
            }
        }

        if (neededTargets.Count > 0)
            _appearance.SetData(ent.Owner, PlumbingVisuals.Running, true);

        if (neededTargets.Count > 0)
            _pullSystem.PullSpecificReagents(ent.Owner, inletNode.PlumbingNet, bufferEnt.Value, neededTargets, ent.Comp.TransferAmount);

        if (!allMet) // KS14: a full buffer with a target still short would otherwise wait forever
            KsFlushGroupsIfTargetsCannotFit(ent, bufferEnt.Value, buffer, outputEnt.Value);

        if (allMet)
        {
            // Start heating only once reagents are ready
            if (_power.IsPowered(ent.Owner))
            {
                ApplyTemperatureControl(ent, bufferEnt.Value, buffer, args.dt);
            }

            // Dont do the reaction until we reach the the target temperature or close enough, but update the ui.
            if (!MathHelper.CloseTo(buffer.Temperature, ent.Comp.TargetTemperature, TemperatureTolerance))
            {
                UpdateUI(ent);
                return;
            }

            ReactionMixerComponent? mixer = null;
            if (ent.Comp.SelectedMixingMode != null)
            {
                mixer = new ReactionMixerComponent
                {
                    ReactionTypes = new List<ProtoId<MixingCategoryPrototype>> { ent.Comp.SelectedMixingMode.Value }
                };
            }

            var reactionOccurred = _reactionSystem.FullyReactSolution(bufferEnt.Value, mixer);

            var products = new List<(ReagentId Reagent, FixedPoint2 Quantity)>();
            foreach (var reagent in buffer.Contents)
            {
                // Skip target reagents still in the input buffer and only move products
                if (ent.Comp.ReagentTargets.ContainsKey(new ProtoId<ReagentPrototype>(reagent.Reagent.Prototype)))
                    continue;

                // KS14 start: an inseparable reagent stays with a target from its group, so the output never splits the group
                if (_ksReagentSeparationSystem.SharesGroupWithAny(reagent.Reagent.Prototype, ent.Comp.ReagentTargets.Keys))
                    continue;
                // KS14 end

                products.Add((reagent.Reagent, reagent.Quantity));
            }

            if (products.Count > 0)
            {
                foreach (var (reagent, quantity) in products)
                {
                    var removed = _solutionSystem.RemoveReagent(bufferEnt.Value, reagent, quantity);
                    if (removed > 0)
                        _solutionSystem.TryAddReagent(outputEnt.Value, reagent, removed, out _, temperature: buffer.Temperature /* KS14: the product brings its heat, as plumbing pulls do */);
                }
            }

            if (reactionOccurred)
            {
                KsFlushGroups(bufferEnt.Value, buffer, outputEnt.Value, ent.Comp.ReagentTargets.Keys); // KS14: what's left of a target's group leaves whole

                // Reset buffer to ambient temperature after any completed reaction pass.
                _solutionSystem.SetTemperature(bufferEnt.Value, Atmospherics.T20C);
                _appearance.SetData(ent.Owner, PlumbingVisuals.Running, false);
            }
        }

        UpdateUI(ent);
    }

    /// <summary>
    ///     Applies temperature control by adding thermal energy to reach target temperature. Adds negative thermal energy for cooling.
    /// </summary>
    private void ApplyTemperatureControl(
        Entity<PlumbingReactorComponent> ent,
        Entity<SolutionComponent> solutionEnt,
        Solution solution,
        float dt)
    {
        var currentTemp = solution.Temperature;
        var targetTemp = ent.Comp.TargetTemperature;

        if (MathHelper.CloseTo(currentTemp, targetTemp, TemperatureTolerance))
            return;

        var heatCap = solution.GetHeatCapacity(ProtoMan);
        if (heatCap <= 0f)
            return; // Don't heat empty solution

        // Calculate max energy we can transfer this tick in joules, watts * seconds = joules
        var maxEnergyTransfer = ent.Comp.HeatTransferPower * dt;

        var tempDiff = targetTemp - currentTemp;
        var energyNeeded = tempDiff * heatCap;

        var energyTransfer = Math.Clamp(energyNeeded, -maxEnergyTransfer, maxEnergyTransfer);

        _solutionSystem.AddThermalEnergy(solutionEnt, energyTransfer);
    }

    private void OnToggle(Entity<PlumbingReactorComponent> ent, ref PlumbingReactorToggleMessage args)
    {
        ent.Comp.Enabled = args.Enabled;
        DirtyField(ent, ent.Comp, nameof(PlumbingReactorComponent.Enabled));
        ClickSound(ent.Owner);
        UpdateUI(ent);

        if (!args.Enabled)
            _appearance.SetData(ent.Owner, PlumbingVisuals.Running, false);
    }

    private void OnSetTarget(Entity<PlumbingReactorComponent> ent, ref PlumbingReactorSetTargetMessage args)
    {
        if (args.Quantity <= 0)
        {
            if (ProtoMan.HasIndex<ReagentPrototype>(args.ReagentId))
                ent.Comp.ReagentTargets.Remove(new ProtoId<ReagentPrototype>(args.ReagentId));
            DirtyField(ent, ent.Comp, nameof(PlumbingReactorComponent.ReagentTargets));
            UpdateUI(ent);
            return;
        }

        if (!ProtoMan.HasIndex<ReagentPrototype>(args.ReagentId))
        {
            _popup.PopupEntity(KsPopupMessage.Create /* KS14: localize popups on the recipient */("plumbing-reactor-invalid-reagent", ("reagent", args.ReagentId)), ent.Owner, args.Actor);
            return;
        }

        // Clamp target quantity to remaining buffer capacity (max volume minus other targets)
        var clampedQuantity = args.Quantity;
        if (_solutionSystem.TryGetSolution(ent.Owner, ent.Comp.BufferSolutionName, out _, out var buffer))
        {
            var otherTargetsTotal = FixedPoint2.Zero;
            var key = new ProtoId<ReagentPrototype>(args.ReagentId);
            foreach (var (protoId, quantity) in ent.Comp.ReagentTargets)
            {
                if (protoId != key)
                    otherTargetsTotal += quantity;
            }

            var remaining = FixedPoint2.Max(buffer.MaxVolume - otherTargetsTotal, FixedPoint2.Zero);
            clampedQuantity = FixedPoint2.Min(clampedQuantity, remaining);
        }

        ent.Comp.ReagentTargets[new ProtoId<ReagentPrototype>(args.ReagentId)] = clampedQuantity;
        DirtyField(ent, ent.Comp, nameof(PlumbingReactorComponent.ReagentTargets));
        ClickSound(ent.Owner);
        UpdateUI(ent);
    }

    private void OnRemoveTarget(Entity<PlumbingReactorComponent> ent, ref PlumbingReactorRemoveTargetMessage args)
    {
        ent.Comp.ReagentTargets.Remove(new ProtoId<ReagentPrototype>(args.ReagentId));
        DirtyField(ent, ent.Comp, nameof(PlumbingReactorComponent.ReagentTargets));
        ClickSound(ent.Owner);
        UpdateUI(ent);
    }

    private void OnClearTargets(Entity<PlumbingReactorComponent> ent, ref PlumbingReactorClearTargetsMessage args)
    {
        ent.Comp.ReagentTargets.Clear();
        DirtyField(ent, ent.Comp, nameof(PlumbingReactorComponent.ReagentTargets));
        ClickSound(ent.Owner);
        UpdateUI(ent);
    }

    private void OnPurge(Entity<PlumbingReactorComponent> ent, ref PlumbingReactorPurgeMessage args)
    {
        var spilled = false;

        if (_solutionSystem.TryGetSolution(ent.Owner, ent.Comp.BufferSolutionName, out var bufferEnt, out var buffer) && buffer.Volume > 0)
        {
            var spillSolution = _solutionSystem.SplitSolution(bufferEnt.Value, buffer.Volume);
            _puddle.TrySpillAt(ent.Owner, spillSolution, out _);
            spilled = true;
        }

        if (_solutionSystem.TryGetSolution(ent.Owner, ent.Comp.OutputSolutionName, out var outputEnt, out var output) && output.Volume > 0)
        {
            var spillSolution = _solutionSystem.SplitSolution(outputEnt.Value, output.Volume);
            _puddle.TrySpillAt(ent.Owner, spillSolution, out _);
            spilled = true;
        }

        if (spilled)
        {
            ClickSound(ent.Owner);
            UpdateUI(ent);
        }
    }

    private void OnSetMixingMode(Entity<PlumbingReactorComponent> ent, ref PlumbingReactorSetMixingModeMessage args)
    {
        if (args.MixingMode == null)
        {
            ent.Comp.SelectedMixingMode = null;
        }
        else
        {
            if (!ProtoMan.HasIndex<MixingCategoryPrototype>(args.MixingMode))
                return;

            ent.Comp.SelectedMixingMode = new ProtoId<MixingCategoryPrototype>(args.MixingMode);
        }

        DirtyField(ent, ent.Comp, nameof(PlumbingReactorComponent.SelectedMixingMode));
        ClickSound(ent.Owner);
        UpdateUI(ent);
    }

    private void OnSetTemperature(Entity<PlumbingReactorComponent> ent, ref PlumbingReactorSetTemperatureMessage args)
    {
        // Clamp to reasonable values
        ent.Comp.TargetTemperature = Math.Clamp(args.Temperature, MinTemperature, MaxTemperature);
        DirtyField(ent, ent.Comp, nameof(PlumbingReactorComponent.TargetTemperature));
        ClickSound(ent.Owner);
        UpdateUI(ent);
    }

    private void OnUIOpened(Entity<PlumbingReactorComponent> ent, ref BoundUIOpenedEvent args)
    {
        UpdateUI(ent);
    }

    private void UpdateUI(Entity<PlumbingReactorComponent> ent)
    {
        var bufferContents = new Dictionary<string, FixedPoint2>();
        var outputContents = new Dictionary<string, FixedPoint2>();
        var currentTemperature = Atmospherics.T20C;

        if (_solutionSystem.TryGetSolution(ent.Owner, ent.Comp.BufferSolutionName, out _, out var buffer))
        {
            foreach (var reagent in buffer.Contents)
            {
                bufferContents[reagent.Reagent.Prototype] = reagent.Quantity;
            }
            currentTemperature = buffer.Temperature;
        }

        if (_solutionSystem.TryGetSolution(ent.Owner, ent.Comp.OutputSolutionName, out _, out var output))
        {
            foreach (var reagent in output.Contents)
            {
                outputContents[reagent.Reagent.Prototype] = reagent.Quantity;
            }
        }

        var reagentTargets = new Dictionary<string, FixedPoint2>();
        foreach (var (protoId, quantity) in ent.Comp.ReagentTargets)
        {
            reagentTargets[protoId.Id] = quantity;
        }

        var state = new PlumbingReactorBoundUserInterfaceState(
            reagentTargets,
            bufferContents,
            outputContents,
            ent.Comp.Enabled,
            ent.Comp.TargetTemperature,
            currentTemperature,
            ent.Comp.SelectedMixingMode?.Id
        );

        _ui.SetUiState(ent.Owner, PlumbingReactorUiKey.Key, state);
    }

    private void ClickSound(EntityUid uid)
    {
        if (TryComp<PlumbingDeviceComponent>(uid, out var device))
            _audio.PlayPvs(device.ClickSound, uid, AudioParams.Default.WithVolume(-2f));
    }
}
