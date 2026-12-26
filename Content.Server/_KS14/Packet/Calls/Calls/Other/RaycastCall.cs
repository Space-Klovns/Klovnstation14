using Content.Server._KS14.Packet.Attributes;
using Content.Server._KS14.Packet.Components;
using Content.Server._KS14.Raycast;
using Content.Shared.Xenoarchaeology.Equipment.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Packet.States.Calls;

public sealed class RaycastCall : DeviceCall
{
    [PacketField(PacketFieldType.Accepts)]
    public int Amount = 1;
    [PacketField(PacketFieldType.Accepts)]
    public float Angle = 30f;
    [PacketField(PacketFieldType.Accepts)]
    public float Range = 5f;

    [PacketField(PacketFieldType.Returns)]
    public RaycastData[] Results = [];
    protected override void GetCall(EntityUid entity, PacketSystem packetSystem, EntityManager entityMan, IPrototypeManager protoMan, PacketExecutorComponent executor)
    {
        if (!entityMan.TryGetComponent<BasicRaycasterComponent>(entity, out var raycasterComponent))
            return;

        Results = [.. packetSystem.RaycasterSystem.Raycast((entity, raycasterComponent), Amount, Angle, Range)];
    }
}
