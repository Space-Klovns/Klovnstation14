using System.Linq;
using Robust.Shared.Prototypes;
using Content.Shared.NodeContainer;
using Content.Shared.NodeContainer.NodeGroups;
using Content.Shared.Power.Components;
using Content.Shared.Power;
using Content.Shared.Tag;
using Content.Shared.Doors.Components;
using Content.Shared.Wall;
using Content.Server.Power.Components;
using Content.Server.Power.Nodes;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenOwnedElectricalSystem
{
    private static readonly ProtoId<TagPrototype> SourceWallTag = "Wall";
    private static readonly ProtoId<TagPrototype> SourceWindowTag = "Window";
    [Dependency] private SharedTransformSystem _sourceTransforms = default!;
    [Dependency] private TagSystem _sourceTags = default!;

    private string? InspectSourceBindings(KsProcgenElectricalScene stage, Func<bool> spend)
    {
        foreach (var source in stage.SourceBindings)
        {
            if (!spend()) return "OwnedElectricalWorkBudget";
            if (!TryComp(source.Uid, out TransformComponent? transform) || !TryComp(source.Uid, out MetaDataComponent? metadata) ||
                (metadata.EntityPrototype?.ID ?? "") != source.PrototypeId || transform.ParentUid != source.ParentUid || transform.Anchored != source.Anchored ||
                _sourceTransforms.GetRelativePosition(transform, stage.GridUid) != source.Position ||
                Angle.ShortestDistance(_sourceTransforms.GetRelativePositionRotation(transform, stage.GridUid).Rotation, source.Rotation).Theta != 0)
                return "OwnedElectricalSourcePoseDrift";
            if (source.Wall && !_sourceTags.HasTag(source.Uid, SourceWallTag) || source.Window && !_sourceTags.HasTag(source.Uid, SourceWindowTag) ||
                source.Door && !HasComp<DoorComponent>(source.Uid)) return "OwnedElectricalSourceStructureDrift";
            if (HasComp<WallMountComponent>(source.Uid) != source.Fact.WallMounted) return "OwnedElectricalSourceMountDrift";
            TryComp(source.Uid, out ExtensionCableReceiverComponent? receiver);
            TryComp(source.Uid, out ApcPowerReceiverComponent? power);
            if ((power != null) != source.Fact.Powered || (receiver != null) != source.Fact.HasReceiver ||
                receiver != null && (receiver.ReceptionRange != source.Fact.ReceptionRange || receiver.Connectable != source.Fact.ReceiverConnectable) || power != null && (!float.IsFinite(power.Load) || power.Load < 0f))
                return "OwnedElectricalSourceConsumerDrift";
            if (source.CableVoltage is { } voltage && (!TryComp(source.Uid, out CableComponent? cable) ||
                cable.CableType != (voltage == Content.Shared._KS14.Procedural.KsProcgenElectricalVoltage.High ? CableType.HighVoltage :
                    voltage == Content.Shared._KS14.Procedural.KsProcgenElectricalVoltage.Medium ? CableType.MediumVoltage : CableType.Apc)))
                return "OwnedElectricalSourceCableDrift";
            if (source.Substation is { } substation)
            {
                if (!HasComp<BatteryComponent>(source.Uid) || !HasComp<PowerNetworkBatteryComponent>(source.Uid) || !HasComp<BatteryChargerComponent>(source.Uid) ||
                    (substation ? !HasComp<BatteryDischargerComponent>(source.Uid) : !HasComp<ApcComponent>(source.Uid) || !HasComp<ApcPowerProviderComponent>(source.Uid)) ||
                    !TryComp<NodeContainerComponent>(source.Uid, out var nodes)) return "OwnedElectricalSourceConverterDrift";
                bool Has(NodeGroupID group) => nodes.Nodes.Values.Any(node => node is CableDeviceNode { Enabled: true } && node.NodeGroupID == group);
                if (!Has(NodeGroupID.MVPower) || !Has(substation ? NodeGroupID.HVPower : NodeGroupID.Apc)) return "OwnedElectricalSourceConverterDrift";
            }
        }
        return null;
    }
}
