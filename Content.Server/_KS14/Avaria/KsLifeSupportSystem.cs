using Content.Server.Atmos.EntitySystems;
using Content.Server.NodeContainer.EntitySystems;
using Content.Server.Power.EntitySystems;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.Piping.Unary.Components;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.NodeContainer;

namespace Content.Server._KS14.Avaria;

/// <summary>Produces oxygen and removes contaminants at vents connected by life-support conduits.</summary>
[RegisterComponent]
public sealed partial class KsLifeSupportComponent : Component
{
    [DataField] public string Node = "life_support";
    [DataField] public string TankSlot = "tank";
    /// <summary>Normal oxygen partial pressure in kPa.</summary>
    [DataField] public float TargetOxygenPressure = 21.3f;
    [DataField] public float MaximumRoomPressure = 125f;
    [DataField] public float OxygenMolesPerSecond = 2f;
    [DataField] public float ScrubMolesPerSecond = 2f;
    [DataField] public HashSet<Gas> FilterGases = new(GasVentScrubberData.DefaultFilterGases);
    [DataField] public float TankTargetPressure = 1000f;
    /// <summary>Seconds to fill an empty tank to the target pressure, regardless of tank size.</summary>
    [DataField] public float TankFillSeconds = 30f;
    [DataField] public float AccumulatedSeconds;
}

/// <summary>A vent operated by connected life-support machines.</summary>
[RegisterComponent]
public sealed partial class KsLifeSupportVentComponent : Component { }

public sealed partial class KsLifeSupportSystem : EntitySystem
{
    [Dependency] private AtmosphereSystem _atmosphere = default!;
    [Dependency] private NodeContainerSystem _nodes = default!;
    [Dependency] private ItemSlotsSystem _slots = default!;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var machines = EntityQueryEnumerator<KsLifeSupportComponent, NodeContainerComponent>();
        while (machines.MoveNext(out var uid, out var machine, out var nodes))
        {
            if (!this.IsPowered(uid, EntityManager))
                continue;

            machine.AccumulatedSeconds += frameTime;
            if (machine.AccumulatedSeconds < 1f)
                continue;
            var elapsed = machine.AccumulatedSeconds;
            machine.AccumulatedSeconds = 0f;

            FillTank(uid, machine, elapsed);
            if (!_nodes.TryGetNode<KsLifeSupportNode>((uid, nodes), machine.Node, out var node) || node.NodeGroup == null)
                continue;

            foreach (var member in node.NodeGroup.Nodes)
            {
                if (!HasComp<KsLifeSupportVentComponent>(member.Owner) || Terminating(member.Owner))
                    continue;
                var air = _atmosphere.GetContainingMixture(member.Owner, excite: true);
                if (air is null || air.Immutable || air.Temperature <= 0f || air.Volume <= 0f)
                    continue;

                var contaminated = 0f;
                foreach (var gas in machine.FilterGases)
                    contaminated += air.GetMoles(gas);
                if (contaminated > 0f)
                {
                    var fraction = Math.Clamp(machine.ScrubMolesPerSecond * elapsed / contaminated, 0f, 1f);
                    foreach (var gas in machine.FilterGases)
                        air.AdjustMoles(gas, -air.GetMoles(gas) * fraction);
                }
                var molesPerKpa = air.Volume / (Atmospherics.R * air.Temperature);
                var oxygenDeficit = machine.TargetOxygenPressure * molesPerKpa - air.GetMoles(Gas.Oxygen);
                var pressureRoom = (machine.MaximumRoomPressure - air.Pressure) * molesPerKpa;
                var supply = Math.Min(machine.OxygenMolesPerSecond * elapsed, Math.Min(oxygenDeficit, pressureRoom));
                if (supply > 0f)
                    air.AdjustMoles(Gas.Oxygen, supply);
            }
        }
    }

    private void FillTank(EntityUid uid, KsLifeSupportComponent machine, float frameTime)
    {
        var tankUid = _slots.GetItemOrNull(uid, machine.TankSlot);
        if (!TryComp<GasTankComponent>(tankUid, out var tank))
            return;

        var air = tank.Air;
        if (air.Immutable || air.Temperature <= 0f || air.Volume <= 0f || machine.TankFillSeconds <= 0f)
            return;

        var target = Math.Min(machine.TankTargetPressure, tank.Overpressure * 0.9f);
        var capacity = target * air.Volume / (Atmospherics.R * air.Temperature);
        var missing = (target - air.Pressure) * air.Volume / (Atmospherics.R * air.Temperature);
        var amount = Math.Min(missing, capacity * frameTime / machine.TankFillSeconds);
        if (amount > 0f)
        {
            air.AdjustMoles(Gas.Oxygen, amount);
            Dirty(tankUid.Value, tank);
        }
    }
}
