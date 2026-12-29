using System.Diagnostics.CodeAnalysis;
using Content.Server.Administration.Logs;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Atmos.Portable;
using Content.Shared._KS14.Examine;
using Content.Shared._KS14.Fluidmos;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Atmos;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Database;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction;
using Content.Shared.Popups;

namespace Content.Server._KS14.Fluidmos.Devices;

/// <summary>
///     Draws reagents off a <see cref="KsReagentTapComponent"/>'s mixture into a held container: liquid as it is, and vapor
///         and reagent-linked gas condensed. Ice, and gases that are no reagent's vapor, stay.
/// </summary>
/// <remarks>
///     Condensing gives off latent heat, and none of it is lost: the drawn solution and the air around the device warm by the
///         same number of degrees. In a room that is hardly any; in vacuum the solution keeps all of it.
/// </remarks>
public sealed partial class KsReagentTapSystem : EntitySystem
{
    [Dependency] private IAdminLogManager _adminLogManager = default!;
    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;
    [Dependency] private KsFluidmosPropertiesSystem _propertiesSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedSolutionContainerSystem _solutionContainerSystem = default!;
    [Dependency] private EntityQuery<RefillableSolutionComponent> _refillableSolutionQuery = default!;
    [Dependency] private EntityQuery<SolutionTransferComponent> _solutionTransferQuery = default!;

    /// <summary>
    ///     One reagent in one form, and the units of it that can be drawn.
    /// </summary>
    private readonly record struct Portion(KsFluidReagentKey Key, KsReagentForm Form, float Units);

    /// <summary>
    ///     A held container that takes reagents.
    /// </summary>
    private readonly record struct Container(EntityUid Uid, Entity<SolutionComponent> Solution, FixedPoint2 Amount);

    [SubscribeLocalEvent]
    private void OnGetPortableScrubberMixture(Entity<PortableScrubberComponent> entity, ref KsGetTappedMixtureEvent args)
    {
        args.Mixture = entity.Comp.Air;
    }

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsReagentTapComponent> entity, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || !TryGetMixture(entity.Owner, out var mixture))
            return;

        using (args.PushKsGroup(nameof(KsReagentTapComponent), KsExaminePriority.State))
        {
            args.PushMarkup(Loc.GetString("ks-reagent-tap-examine", ("units", GetAvailableUnits(entity, mixture))));
        }
    }

    /// <summary>
    ///     After everything else an item may do to the device, so that tools, tanks and panels come first.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnAfterInteractUsing(Entity<KsReagentTapComponent> entity, ref AfterInteractUsingEvent args)
    {
        if (args.Handled ||
            !args.CanReach ||
            !TryGetContainer(args.Used, out var container) ||
            !TryGetMixture(entity.Owner, out var mixture))
            return;

        args.Handled = true;
        Fill(entity, mixture, container.Value, args.User);
    }

    /// <summary>
    ///     Units that can be drawn off now: what the examine text tells.
    /// </summary>
    public float GetAvailableUnits(Entity<KsReagentTapComponent> entity, GasMixture mixture)
    {
        var units = 0f;
        foreach (var portion in GetPortions(entity.Comp, mixture))
            units += portion.Units;

        return units;
    }

    private bool TryGetMixture(EntityUid uid, [NotNullWhen(true)] out GasMixture? mixture)
    {
        var ev = new KsGetTappedMixtureEvent(null);
        RaiseLocalEvent(uid, ref ev);
        mixture = ev.Mixture;
        return mixture is { Immutable: false };
    }

    /// <summary>
    ///     Only what is poured into by hand: a welder can be refilled too, but has no transfer amount.
    /// </summary>
    private bool TryGetContainer(EntityUid uid, [NotNullWhen(true)] out Container? container)
    {
        container = null;
        if (!_solutionTransferQuery.TryComp(uid, out var transferComponent) ||
            !transferComponent.CanReceive ||
            !_refillableSolutionQuery.TryComp(uid, out var refillableComponent) ||
            !_solutionContainerSystem.TryGetRefillableSolution((uid, refillableComponent), out var solutionEntity, out _))
            return false;

        var amount = FixedPoint2.Min(transferComponent.TransferAmount, refillableComponent.MaxRefill ?? transferComponent.TransferAmount);
        container = new Container(uid, solutionEntity.Value, amount);
        return true;
    }

    private void Fill(Entity<KsReagentTapComponent> entity, GasMixture mixture, Container container, EntityUid userUid)
    {
        // Asked of both, as in a transfer between two containers: a sealed one refuses.
        var ev = new SolutionTransferAttemptEvent(entity.Owner, container.Uid);
        RaiseLocalEvent(entity.Owner, ref ev);
        if (ev.CancelReason == null)
            RaiseLocalEvent(container.Uid, ref ev);

        if (ev.CancelReason is { } reason)
        {
            _popupSystem.PopupEntity(reason, container.Uid, userUid);
            return;
        }

        var portions = GetPortions(entity.Comp, mixture);
        if (portions.Count == 0)
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-reagent-tap-empty", ("device", entity.Owner)), entity.Owner, userUid);
            return;
        }

        var targetSolution = container.Solution.Comp.Solution;
        if (targetSolution.AvailableVolume <= FixedPoint2.Zero)
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create("comp-solution-transfer-is-full", ("target", container.Uid)), container.Uid, userUid);
            return;
        }

        var drawn = Draw(entity.Owner, mixture, portions, FixedPoint2.Min(container.Amount, targetSolution.AvailableVolume));
        var amount = drawn.Volume;
        var toTheBrim = amount == targetSolution.AvailableVolume;
        _adminLogManager.Add(LogType.Action,
            LogImpact.Medium,
            $"{ToPrettyString(userUid):player} drew {SharedSolutionContainerSystem.ToPrettyString(drawn)} from {ToPrettyString(entity.Owner):source} into {ToPrettyString(container.Uid):target}, which held {SharedSolutionContainerSystem.ToPrettyString(targetSolution)}");
        _solutionContainerSystem.AddSolution(container.Solution, drawn);

        var transferredEvent = new SolutionTransferredEvent(entity.Owner, container.Uid, userUid, amount);
        RaiseLocalEvent(container.Uid, ref transferredEvent);

        _popupSystem.PopupEntity(KsPopupMessage.Create(toTheBrim ? "comp-solution-transfer-fill-fully" : "comp-solution-transfer-fill-normal",
                ("owner", entity.Owner),
                ("amount", amount),
                ("target", container.Uid)),
            container.Uid,
            userUid);
    }

    /// <summary>
    ///     What can be drawn, leaving out what is too little for a solution to hold.
    /// </summary>
    private List<Portion> GetPortions(KsReagentTapComponent tapComponent, GasMixture mixture)
    {
        var portions = new List<Portion>();
        if (mixture.Fluid is { } fluid)
        {
            for (var i = 0; i < fluid.Count; i++)
            {
                var key = fluid.Reagents.GetKey(i);
                var amount = fluid.Reagents.GetAmount(i);
                if (tapComponent.Liquid)
                    AddPortion(portions, new Portion(key, KsReagentForm.Liquid, amount.Liquid));

                if (tapComponent.Vapor)
                    AddPortion(portions, new Portion(key, KsReagentForm.Vapor, amount.Vapor / _propertiesSystem.GetMolesPerUnit(key.Prototype)));
            }
        }

        if (!tapComponent.Vapor)
            return portions;

        foreach (var properties in _propertiesSystem.ByGas)
        {
            if (properties != null)
                AddPortion(portions,
                    new Portion(new KsFluidReagentKey(properties.Id, null), KsReagentForm.LinkedGas, mixture.GetMoles(properties.GasIndex) / properties.MolesPerUnit));
        }

        return portions;
    }

    private static void AddPortion(List<Portion> portions, Portion portion)
    {
        if (portion.Units >= (float)FixedPoint2.Epsilon)
            portions.Add(portion);
    }

    /// <summary>
    ///     Takes <paramref name="wanted"/> units, or all there are, spread across the portions in proportion.
    /// </summary>
    private Solution Draw(EntityUid deviceUid, GasMixture mixture, List<Portion> portions, FixedPoint2 wanted)
    {
        var available = 0f;
        foreach (var portion in portions)
            available += portion.Units;

        var ratio = MathF.Min((float)wanted / available, 1f);
        var quantities = new FixedPoint2[portions.Count];
        var missing = wanted;
        for (var i = 0; i < quantities.Length; i++)
        {
            quantities[i] = FixedPoint2.Min(FixedPoint2.New(portions[i].Units * ratio), missing);
            missing -= quantities[i];
        }

        // Each share is cut to a hundredth of a unit. What that leaves short is made up from whatever has some left.
        for (var i = 0; i < quantities.Length && missing > FixedPoint2.Zero; i++)
        {
            var extra = FixedPoint2.New(MathF.Min(portions[i].Units - (float)quantities[i], (float)missing));
            quantities[i] += extra;
            missing -= extra;
        }

        var solution = new Solution { Temperature = mixture.Temperature };
        var heat = 0f;
        for (var i = 0; i < quantities.Length; i++)
        {
            if (quantities[i] <= FixedPoint2.Zero)
                continue;

            Take(mixture, portions[i], (float)quantities[i]);
            solution.AddReagent(portions[i].Key.ToReagentId(), quantities[i]);
            if (portions[i].Form != KsReagentForm.Liquid)
                heat += CondensationHeat(portions[i].Key, mixture.Temperature) * (float)quantities[i];
        }

        SpreadHeat(deviceUid, solution, heat);
        return solution;
    }

    /// <summary>
    ///     Takes units of one reagent in one form out of the mixture, at its temperature.
    /// </summary>
    private void Take(GasMixture mixture, Portion portion, float units)
    {
        var moles = units * _propertiesSystem.GetMolesPerUnit(portion.Key.Prototype);
        if (portion.Form == KsReagentForm.LinkedGas)
        {
            if (!_propertiesSystem.TryGetProperties(portion.Key.Prototype, out var properties))
                return;

            mixture.SetMoles(properties.GasIndex, KsFluidAmount.Remainder(mixture.GetMoles(properties.GasIndex), moles));
            return;
        }

        var reagents = mixture.Fluid!.Reagents;
        if (!reagents.TryGetAmount(portion.Key, out var amount))
            return;

        if (portion.Form == KsReagentForm.Vapor)
            amount.Vapor = KsFluidAmount.Remainder(amount.Vapor, moles);
        else
            amount.Liquid = KsFluidAmount.Remainder(amount.Liquid, units);

        reagents.Set(portion.Key, amount, keepTraces: true);
    }

    /// <summary>
    ///     Joules a unit of vapor gives off by condensing at a temperature: its latent heat, and the difference between what it
    ///         held as vapor and holds as liquid.
    /// </summary>
    private float CondensationHeat(KsFluidReagentKey key, float temperature)
    {
        return _propertiesSystem.TryGetProperties(key.Prototype, out var properties)
            ? properties.LatentHeat + temperature * (properties.VaporHeatCapacityPerUnit - properties.SpecificHeat)
            : 0f;
    }

    /// <summary>
    ///     Warms the solution and the air around the device by the same number of degrees. Vapor hot enough takes heat to
    ///         condense instead, which comes out of the solution alone: thin air could not give that much.
    /// </summary>
    private void SpreadHeat(EntityUid deviceUid, Solution solution, float heat)
    {
        if (heat == 0f)
            return;

        var air = _atmosphereSystem.GetContainingMixture(deviceUid, excite: true);
        // Vacuum takes none. Space reports a heat capacity even empty, so moles decide it.
        var hasAir = heat > 0f && air is { TotalMoles: > 0f };
        // An immutable mixture with air in it (a planet's atmosphere) takes any heat unchanged.
        if (hasAir && air!.Immutable)
            return;

        var airHeatCapacity = hasAir ? _atmosphereSystem.GetHeatCapacity(air!, applyScaling: false) : 0f;
        var heatCapacity = airHeatCapacity + solution.GetHeatCapacity(ProtoMan);
        if (heatCapacity <= 0f)
            return;

        var warming = heat / heatCapacity;
        solution.Temperature += warming;
        if (hasAir)
            air!.Temperature += warming;
    }
}
