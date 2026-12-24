using Content.Server._KS14.Packet.Attributes;
using Content.Server._KS14.Packet.Components;
using Content.Server.Chemistry.Components;
using Content.Shared._FarHorizons.Power.Generation.FissionGenerator;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Packet.States;

public sealed class SolutionState : DeviceCall
{
    /// <summary>
    /// The solution to read, "buffer" for a chem master's. All of the device's solutions if not given.
    /// </summary>
    [PacketField(PacketFieldType.Accepts)]
    public string? SolutionName;

    [PacketField(PacketFieldType.Returns)]
    public ProtoId<ReagentPrototype>[] Reagents = [];
    [PacketField(PacketFieldType.Returns)]
    public float[] Quantity = [];

    protected override void GetCall(EntityUid entity, PacketSystem packetSystem, EntityManager entityMan, IPrototypeManager protoMan, PacketExecutorComponent executor)
    {
        var reagents = new List<ProtoId<ReagentPrototype>>();
        var quantities = new List<float>();
        foreach (var (name, solutionEntity) in packetSystem.SolutionContainerSystem.EnumerateSolutions(entity))
        {
            if (SolutionName != null && name != SolutionName)
                continue;

            foreach (var (reagent, quantity) in solutionEntity.Comp.Solution.Contents)
            {
                reagents.Add(reagent.Prototype);
                quantities.Add((float)quantity);
            }
        }

        Reagents = reagents.ToArray();
        Quantity = quantities.ToArray();
    }
}
