using System.Linq;
using System.Globalization;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Procedural.Editor;

/// <summary>Versioned convenience authoring for complete table/device/seating relational families.</summary>
[Serializable, NetSerializable, DataDefinition]
public sealed partial class KsProcgenThemeArrangementValues
{
    [DataField] public int SchemaVersion = 1;
    [DataField] public string Id = "Arrangement";
    [DataField] public string SupportEntity = "Table";
    [DataField] public bool VaultRequired = true;
    [DataField] public bool IncludeDevice = true;
    [DataField] public string DeviceEntity = "KitchenMicrowave";
    [DataField] public bool OnSurface = true;
    [DataField] public bool FaceOpenSpace = true;
    [DataField] public bool PreferCorner;
    [DataField] public int SeatCount = 2;
    [DataField] public string SeatEntity = "ChairOfficeLight";
    [DataField] public bool SeatsFaceDevice;
    [DataField] public bool UseAssociatedSeat;
    [DataField] public bool AllowNoSeats;
    [DataField] public bool AllowStandingDevice;

    public KsProcgenThemeArrangementValues Copy() => new()
    {
        SchemaVersion = SchemaVersion, Id = Id, SupportEntity = SupportEntity, VaultRequired = VaultRequired,
        IncludeDevice = IncludeDevice, DeviceEntity = DeviceEntity, OnSurface = OnSurface, FaceOpenSpace = FaceOpenSpace,
        PreferCorner = PreferCorner, SeatCount = SeatCount, SeatEntity = SeatEntity, SeatsFaceDevice = SeatsFaceDevice,
        UseAssociatedSeat = UseAssociatedSeat, AllowNoSeats = AllowNoSeats, AllowStandingDevice = AllowStandingDevice,
    };

    public bool ValidFields() => SchemaVersion == 1 && KsProcgenAreaNormalizer.ValidId(Id) &&
        Entity(SupportEntity) && DeviceEntity != null && DeviceEntity.Length <= 256 && SeatEntity != null && SeatEntity.Length <= 256 &&
        (!IncludeDevice || Entity(DeviceEntity)) && SeatCount is >= 0 and <= 4 && (SeatCount == 0 || Entity(SeatEntity));

    private static bool Entity(string? id) => !string.IsNullOrWhiteSpace(id) && id.Length <= 256 && !id.Any(char.IsControl);

    public bool SameValues(KsProcgenThemeArrangementValues? other) => other != null && SchemaVersion == other.SchemaVersion && Id == other.Id &&
        SupportEntity == other.SupportEntity && VaultRequired == other.VaultRequired && IncludeDevice == other.IncludeDevice &&
        DeviceEntity == other.DeviceEntity && OnSurface == other.OnSurface && FaceOpenSpace == other.FaceOpenSpace && PreferCorner == other.PreferCorner &&
        SeatCount == other.SeatCount && SeatEntity == other.SeatEntity && SeatsFaceDevice == other.SeatsFaceDevice &&
        UseAssociatedSeat == other.UseAssociatedSeat && AllowNoSeats == other.AllowNoSeats && AllowStandingDevice == other.AllowStandingDevice;

    public KsProcgenThemeAssemblyChoice Choice() => new(Id, [], 1 + (IncludeDevice ? 1 : 0) + SeatCount,
        1 + (AllowNoSeats && SeatCount > 0 ? 1 : 0) + (AllowStandingDevice && IncludeDevice ? 1 : 0));

    public KsProcgenAssemblySpec BuildAssembly()
    {
        var primary = BuildCore("Base", SeatCount, standing: false);
        var result = new KsProcgenAssemblySpec { AnchorMember = primary.AnchorMember, Members = primary.Members, Relations = primary.Relations };
        if (AllowNoSeats && SeatCount > 0) result.Variants.Add(BuildCore("NoSeats", 0, standing: false));
        if (AllowStandingDevice && IncludeDevice) result.Variants.Add(BuildCore("StandingDevice", 0, standing: true));
        return result;
    }

    private KsProcgenAssemblyVariant BuildCore(string id, int seats, bool standing)
    {
        var core = new KsProcgenAssemblyVariant { Id = id, AnchorMember = standing ? "Device" : "Support" };
        if (!standing)
            core.Members.Add(new()
            {
                Id = "Support", Entity = SupportEntity, Role = KsProcgenEntityRole.PrimaryFurniture,
                Movement = VaultRequired ? KsProcgenMovementClass.VaultRequired : KsProcgenMovementClass.Blocks,
                RotationMode = KsProcgenMemberRotation.Independent,
            });
        if (IncludeDevice)
        {
            core.Members.Add(new()
            {
                Id = "Device", Entity = DeviceEntity, Role = KsProcgenEntityRole.Equipment,
                Movement = KsProcgenMovementClass.Blocks, RotationMode = KsProcgenMemberRotation.Independent,
                RequiresInteractionApproach = true,
            });
            if (!standing)
                core.Relations.Add(new()
                {
                    Id = "DevicePosition", Subject = "Device", Target = "Support",
                    Kind = OnSurface ? KsProcgenRelationKind.OnSurface : KsProcgenRelationKind.AdjacentTo,
                    MaximumDistance = OnSurface ? 4 : 1,
                });
            if (FaceOpenSpace)
                core.Relations.Add(new()
                {
                    Id = "DeviceFront", Subject = "Device", Kind = KsProcgenRelationKind.FacingOpenSpace,
                    ApproachPolicy = UseAssociatedSeat && seats > 0 ? KsProcgenApproachPolicy.EmptyOrAssociatedSeat : KsProcgenApproachPolicy.EmptyFloor,
                });
        }
        for (var seat = 1; seat <= seats; seat++)
        {
            var name = "Seat" + seat.ToString(CultureInfo.InvariantCulture);
            core.Members.Add(new()
            {
                Id = name, Entity = SeatEntity, Role = KsProcgenEntityRole.Seat, Movement = KsProcgenMovementClass.Clear,
                RotationMode = KsProcgenMemberRotation.Independent,
            });
            core.Relations.Add(new() { Id = name + "Position", Subject = name, Target = "Support", Kind = KsProcgenRelationKind.AdjacentTo, MaximumDistance = 1 });
            core.Relations.Add(new()
            {
                Id = name + "Facing", Subject = name, Target = SeatsFaceDevice && IncludeDevice ? "Device" : "Support",
                Kind = KsProcgenRelationKind.FacingTarget,
            });
        }
        if (IncludeDevice && UseAssociatedSeat && seats > 0)
            core.Relations.Add(new()
            {
                Id = "DeviceSeat", Subject = "Device", Target = "Seat1", Kind = KsProcgenRelationKind.UsesSeat,
                ApproachPolicy = KsProcgenApproachPolicy.EmptyOrAssociatedSeat,
            });
        if (PreferCorner && !standing)
            core.Relations.Add(new()
            {
                Id = "SupportCorner", Subject = "Support", Kind = KsProcgenRelationKind.AtCorner, Severity = KsProcgenRelationSeverity.Preferred,
            });
        return core;
    }
}
