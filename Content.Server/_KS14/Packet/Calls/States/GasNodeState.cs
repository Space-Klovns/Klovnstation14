using Content.Server._KS14.Packet.Attributes;
using Content.Server._KS14.Packet.Components;
using Content.Server.NodeContainer.NodeGroups;
using Content.Server.NodeContainer.Nodes;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.EntitySystems;
using Content.Shared.Atmos.Piping.Binary.Components;
using Content.Shared.NodeContainer;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Packet.States;

public sealed class GasNodeState : DeviceCall
{
    [PacketField(PacketFieldType.Accepts)]
    public string NodeName = "pipe";

    [PacketField(PacketFieldType.Returns)]
    public string[] Gas = [];
    [PacketField(PacketFieldType.Returns)]
    public float[] Moles = [];
    [PacketField(PacketFieldType.Returns)]
    public float Temperature { get; set; }
    [PacketField(PacketFieldType.Returns)]
    public float TotalMoles  { get; set; }
    [PacketField(PacketFieldType.Returns)]
    public float Pressure { get; set; }

    protected override void GetCall(EntityUid entity, PacketSystem packetSystem, EntityManager entityMan, IPrototypeManager protoMan, PacketExecutorComponent executor)
    {
        if (!entityMan.TryGetComponent<NodeContainerComponent>(entity, out var nodes))
            return;

        if (!nodes.Nodes.TryGetValue(NodeName, out var node) ||
            node is not PipeNode pipeNode)
            return;

        var gasEnum = new GasMixture.GasEnumerator(pipeNode.Air);

        var gases = new List<string>();
        var moles = new List<float>();
        while (gasEnum.MoveNext())
        {
            if (gasEnum.Current.moles == 0)
                continue;

            gases.Add(gasEnum.Current.gas.ToString());
            moles.Add(gasEnum.Current.moles);
        }

        Gas = gases.ToArray();
        Moles = moles.ToArray();
        Temperature = pipeNode.Air.Temperature;
        Pressure = pipeNode.Air.Pressure;
        TotalMoles = pipeNode.Air.TotalMoles;
    }
}
