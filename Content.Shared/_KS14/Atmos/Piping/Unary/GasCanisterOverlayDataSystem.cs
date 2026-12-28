using System.Numerics;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.EntitySystems;
using Content.Shared.Atmos.Piping.Unary.Components;
using Content.Shared.Atmos.Piping.Unary.Systems;
using Robust.Shared.Network;

namespace Content.Shared._KS14.Atmos.Piping.Unary;

public sealed partial class GasCanisterOverlayDataSystem : EntitySystem
{
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private SharedAtmosphereSystem _atmosphereSystem = default!;
    [Dependency] private SharedGasTileOverlaySystem _gasTileOverlaySystem = default!;
    [Dependency] private KsFluidmosPropertiesSystem _fluidmosPropertiesSystem = default!;

    [Dependency] private EntityQuery<GasCanisterComponent> _canisterQuery = default!;

    [SubscribeLocalEvent]
    private void OnCanisterInit(Entity<GasCanisterOverlayComponent> entity, ref ComponentInit args)
    {
        // The client applies the component state before this event; don't wipe the percentages it just received.
        if (entity.Comp.AppearanceGasPercentages is not { Length: var length } ||
            length != _gasTileOverlaySystem.VisibleGasId.Length)
        {
            entity.Comp.AppearanceGasPercentages = new byte[_gasTileOverlaySystem.VisibleGasId.Length];
        }
    }

    public void UpdateCanisterAppearance(Entity<GasCanisterOverlayComponent?> entity, GasCanisterComponent canisterComponent)
    {
        if (!Resolve(entity, ref entity.Comp))
            return;

        // Called every atmos tick for every canister: only dirty when what is sent has changed.
        var totalMoles = canisterComponent.Air.TotalMoles;
        var changed = entity.Comp.NetworkedMoles != totalMoles;
        entity.Comp.NetworkedMoles = totalMoles;

        for (var i = 0; i < _gasTileOverlaySystem.VisibleGasId.Length; i++)
        {
            var allGasId = _gasTileOverlaySystem.VisibleGasId[i];

            // A canister of nothing but liquid has no moles to divide by.
            var percentage = totalMoles > 0f
                ? (byte)(canisterComponent.Air[allGasId] / totalMoles * byte.MaxValue)
                : (byte)0;
            changed |= entity.Comp.AppearanceGasPercentages[i] != percentage;
            entity.Comp.AppearanceGasPercentages[i] = percentage;
        }

        // Do firestate
        var previous = (entity.Comp.FireState, entity.Comp.LiquidFill, entity.Comp.SolidFill, entity.Comp.LiquidColor);
        if (!_atmosphereSystem.IsMixtureIgnitable(canisterComponent.Air) ||
            canisterComponent.Air.Temperature < Atmospherics.FireMinimumTemperatureToExist)
        {
            entity.Comp.FireState = 0;
        }
        else // random number lol
            entity.Comp.FireState = canisterComponent.Air.Temperature > 750f ? (byte)3 : (byte)2;

        UpdateFluidAppearance((entity.Owner, entity.Comp), canisterComponent.Air.Fluid);
        if (changed || previous != (entity.Comp.FireState, entity.Comp.LiquidFill, entity.Comp.SolidFill, entity.Comp.LiquidColor))
            Dirty(entity.Owner, entity.Comp);
    }

    /// <summary>
    ///     The liquid and ice levels in the canister's window, and the liquid's colour. The caller dirties the component.
    /// </summary>
    private void UpdateFluidAppearance(Entity<GasCanisterOverlayComponent> entity, KsFluidMixture? fluid)
    {
        var liquidFill = Fill(entity.Comp, fluid?.LiquidUnits ?? 0f);
        var solidFill = Fill(entity.Comp, fluid?.SolidUnits ?? 0f);
        var liquidColor = entity.Comp.LiquidColor;

        if (fluid != null && liquidFill > 0)
        {
            var mixed = Vector4.Zero;
            var weight = 0f;
            foreach (var (key, amount) in fluid.Reagents)
            {
                if (amount.Liquid <= 0f || !_fluidmosPropertiesSystem.TryGetProperties(key.Prototype, out var properties))
                    continue;

                var color = properties.Color;
                mixed += new Vector4(color.R, color.G, color.B, color.A) * amount.Liquid;
                weight += amount.Liquid;
            }

            if (weight > 0f)
            {
                mixed /= weight;
                liquidColor = new Color(mixed.X, mixed.Y, mixed.Z, mixed.W);
            }
        }

        entity.Comp.LiquidFill = liquidFill;
        entity.Comp.SolidFill = solidFill;
        entity.Comp.LiquidColor = liquidColor;
    }

    private static byte Fill(GasCanisterOverlayComponent component, float units)
    {
        if (units <= 0f || component.FullWindowUnits <= 0f)
            return 0;

        // At least one step, so any liquid at all shows.
        return (byte)Math.Clamp(MathF.Ceiling(units / component.FullWindowUnits * byte.MaxValue), 1f, byte.MaxValue);
    }

    [SubscribeLocalEvent(after: [typeof(SharedGasCanisterSystem)])]
    private void OnCanisterMapInit(Entity<GasCanisterOverlayComponent> entity, ref MapInitEvent args)
    {
        if (!_netManager.IsServer)
            return;

        if (!_canisterQuery.TryGetComponent(entity.Owner, out var canisterComponent))
            return;


        UpdateCanisterAppearance(entity!, canisterComponent);
    }
}
