using System.Collections.Generic;
using System.Linq;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Maths;

namespace Content.MapRenderer._KS14.Procedural;

internal static class ProcgenShowcaseDefinitions
{
    internal const int MinimumRoomFloorCells = 18;
    internal const int MaximumRoomFloorCells = 32;

    internal static readonly string[] Names = ["department-block", "department-wing", "department-courtyard"];

    internal static KsProcgenRequest Request(string name, int seed)
    {
        var width = name == "department-wing" ? 13 : 12;
        var height = name == "department-courtyard" ? 11 : 10;
        var cells = Enumerable.Range(0, width).SelectMany(x => Enumerable.Range(0, height)
            .Select(y => new Vector2i(x, y))).Where(cell => name switch
            {
                "department-wing" => cell.X < 10 || cell.Y < 7,
                "department-courtyard" => cell.X < 4 || cell.X >= 7 || cell.Y < 4 || cell.Y >= 7,
                _ => true,
            }).ToList();
        var target = cells.ToHashSet();
        var envelope = new HashSet<Vector2i>();
        foreach (var cell in cells)
        foreach (var offset in new[] { new Vector2i(1, 0), new Vector2i(-1, 0), new Vector2i(0, 1), new Vector2i(0, -1) })
            if (!target.Contains(cell + offset)) envelope.Add(cell + offset);
        return new()
        {
            SchemaVersion = 2, RequestId = "DepartmentShowcase/" + name, Seed = seed,
            ConnectivityPolicy = KsProcgenConnectivityPolicy.PerIsland, EntranceDomain = new(),
            Shape = new() { Cells = cells, EnvelopeCells = envelope.ToList() },
            SizeMix = [new() { Id = "DepartmentRoom", MinCells = MinimumRoomFloorCells, MaxCells = MaximumRoomFloorCells, TargetCount = 4 }],
        };
    }

    internal static KsProcgenContentDraftSpec Content()
    {
        var spec = new KsProcgenContentDraftSpec
        {
            DocumentId = "DepartmentRoomShowcases",
            Themes = new() { ["DepartmentShowcase"] = new()
            {
                Parent = "KsProcgenSimpleOffice", LightingPacks = [],
                Goals = new() { FurnishingDensity = 0, KeepCenterOpen = true },
                EntityPacks = [new() { Pack = "Kitchen" }, new() { Pack = "Chemistry" }, new() { Pack = "Engineering" }],
            } },
        };
        spec.Assemblies["KitchenCounter"] = Bench("KitchenMicrowave", "FoodPlate", "Table", equipment: true);
        spec.Assemblies["ChemistryCounter"] = Bench("Beaker", "LargeBeaker", "TableReinforced");
        spec.Assemblies["EngineeringWorkbench"] = Bench("Wrench", "Welder", "TableReinforced");
        spec.Assemblies["GrillStation"] = Tabletop("KitchenElectricGrill", "Table");
        spec.Assemblies["GrinderStation"] = Tabletop("KitchenReagentGrinder", "TableReinforced");
        spec.Assemblies["ChargerStation"] = Tabletop("PowerCellRecharger", "TableReinforced");
        spec.Assemblies["DiningSet"] = new()
        {
            AnchorMember = "Table",
            Members = [Member("Table", "Table", table: true), new()
            {
                Id = "Chair", Entity = "ChairWood", Role = KsProcgenEntityRole.Seat,
                Movement = KsProcgenMovementClass.Clear, RotationMode = KsProcgenMemberRotation.Independent,
            }],
            Relations = [new() { Id = "Beside", Subject = "Chair", Target = "Table", Kind = KsProcgenRelationKind.AdjacentTo, MaximumDistance = 1 },
                new() { Id = "Towards", Subject = "Chair", Target = "Table", Kind = KsProcgenRelationKind.FacingTarget }],
        };
        spec.Entities["Kitchen"] = new()
        {
            Tags = ["kitchen"], ActivityTags = ["cooking"],
            Entries = [Equipment("Sink", "Sink")],
            Assemblies = [Assembly("KitchenCounter"), Assembly("GrillStation"), Assembly("DiningSet")],
        };
        spec.Entities["Chemistry"] = new()
        {
            Tags = ["chemistry"], ActivityTags = ["chemistry"],
            Entries = [Equipment("ChemMaster", "ChemMaster"), Equipment("Dispenser", "ChemDispenser")],
            Assemblies = [Assembly("ChemistryCounter"), Assembly("GrinderStation")],
        };
        spec.Entities["Engineering"] = new()
        {
            Tags = ["engineering"], ActivityTags = ["equipment"],
            Entries = [Equipment("SuitLocker", "SuitStorageEngi"), Equipment("GearLocker", "LockerEngineerFilled")],
            Assemblies = [Assembly("EngineeringWorkbench"), Assembly("ChargerStation")],
        };
        return spec;
    }

    private static KsProcgenEntityEntry Equipment(string id, string prototype) => new()
    {
        Id = id, Entity = prototype, MinimumCount = 1, Role = KsProcgenEntityRole.Equipment, RequiresInteractionApproach = true,
    };

    private static KsProcgenAssemblyReference Assembly(string id) => new() { Id = id, Assembly = id, MinimumCount = 1 };

    private static KsProcgenAssemblyMember Member(string id, string prototype, bool table = false) => new()
    {
        Id = id, Entity = prototype, Role = table ? KsProcgenEntityRole.PrimaryFurniture : KsProcgenEntityRole.Consumable,
        Movement = table ? KsProcgenMovementClass.VaultRequired : KsProcgenMovementClass.Clear,
    };

    private static KsProcgenAssemblySpec Tabletop(string prototype, string table) => new()
    {
        AnchorMember = "Table",
        Members = [Member("Table", table, table: true), new()
        {
            Id = "Machine", Entity = prototype, Role = KsProcgenEntityRole.Equipment,
            RequiresInteractionApproach = true, RotationMode = KsProcgenMemberRotation.Independent,
        }],
        Relations = [new() { Id = "Supported", Subject = "Machine", Target = "Table", Kind = KsProcgenRelationKind.OnSurface },
            new() { Id = "OpenFront", Subject = "Machine", Kind = KsProcgenRelationKind.FacingOpenSpace }],
    };

    private static KsProcgenAssemblySpec Bench(string first, string second, string table, bool equipment = false)
    {
        var device = Member("FirstItem", first);
        if (equipment)
        {
            device.Role = KsProcgenEntityRole.Equipment;
            device.RequiresInteractionApproach = true;
            device.RotationMode = KsProcgenMemberRotation.Independent;
        }
        var spec = new KsProcgenAssemblySpec
        {
            AnchorMember = "FirstTable",
            Members = [Member("FirstTable", table, table: true), Member("SecondTable", table, table: true), device, Member("SecondItem", second)],
            Relations = [new() { Id = "Counter", Subject = "SecondTable", Target = "FirstTable", Kind = KsProcgenRelationKind.AdjacentTo, MaximumDistance = 1 },
                new() { Id = "FirstSurface", Subject = "FirstItem", Target = "FirstTable", Kind = KsProcgenRelationKind.OnSurface },
                new() { Id = "SecondSurface", Subject = "SecondItem", Target = "SecondTable", Kind = KsProcgenRelationKind.OnSurface }],
        };
        if (equipment) spec.Relations.Add(new() { Id = "OpenFront", Subject = "FirstItem", Kind = KsProcgenRelationKind.FacingOpenSpace });
        return spec;
    }
}
