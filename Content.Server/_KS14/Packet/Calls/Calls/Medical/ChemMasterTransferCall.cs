using Content.Server._KS14.Packet.Attributes;
using Content.Server._KS14.Packet.Components;
using Content.Server.Ame.Components;
using Content.Server.Chemistry.Components;
using Content.Server.Lathe;
using Content.Shared._FarHorizons.Power.Generation.FissionGenerator;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Content.Shared.Materials;
using Content.Shared.Research.Prototypes;
using Content.Shared.VendingMachines;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Packet.States.Calls;

public sealed class ChemMasterTransferCall : DeviceCall
{
    [PacketField(PacketFieldType.Accepts)]
    public string? Mode { get; set; }

    [PacketField(PacketFieldType.Accepts)]
    public string[] Reagents = [];
    [PacketField(PacketFieldType.Accepts)]
    public float[] Amount = [];

    [PacketField(PacketFieldType.Accepts)]
    public bool? FromBuffer { get; set; }
    protected override void GetCall(EntityUid entity, PacketSystem packetSystem, EntityManager entityMan, IPrototypeManager protoMan, PacketExecutorComponent executor)
    {
        if (!entityMan.TryGetComponent<ChemMasterComponent>(entity, out var chemMasterComponent))
            return;

        ChemMasterMode mode = chemMasterComponent.Mode;

        if (Enum.TryParse<ChemMasterMode>(Mode, out var chemMode))
            mode =  chemMode;

        // The script can give fewer amounts than reagents, and amounts that aren't any.
        var count = Math.Min(Reagents.Length, Amount.Length);
        for (var i = 0; i < count; i++)
        {
            if (!float.IsFinite(Amount[i]) || Amount[i] <= 0f)
                continue;

            var reagentId = new ReagentId(Reagents[i], null);
            var amount = FixedPoint2.New(Amount[i]);

            switch (mode)
            {
                case ChemMasterMode.Transfer:
                    packetSystem.ChemMasterSystem.TransferReagents((entity, chemMasterComponent), reagentId, amount, FromBuffer ?? true);
                    break;
                case ChemMasterMode.Discard:
                    packetSystem.ChemMasterSystem.DiscardReagents((entity, chemMasterComponent), reagentId, amount, FromBuffer ?? true);
                    break;
            }
        }
    }
}
