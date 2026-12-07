using System.Globalization;
using System.Linq;
using Robust.Shared.Maths;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Procedural.Editor;

[Serializable, NetSerializable, DataDefinition]
public sealed partial class KsProcgenThemeAssemblyMemberValues
{
    [DataField] public string Id = "Member";
    [DataField] public string Entity = "Table";
    [DataField] public bool UseBinding;
    [DataField] public string Binding = string.Empty;
    [DataField] public int Minimum = 1;
    [DataField] public int Maximum = 1;
    [DataField] public KsProcgenEntityRole Role;
    [DataField] public KsProcgenMovementClass Movement = KsProcgenMovementClass.Blocks;
    [DataField] public string Footprint = "0,0";
    [DataField] public string Turns = "0;1;2;3";
    [DataField] public KsProcgenMemberRotation Rotation;
    [DataField] public int LocalTurn;
    [DataField] public bool RequiresApproach;
    [DataField] public string Landing = string.Empty;

    public KsProcgenThemeAssemblyMemberValues Copy() => (KsProcgenThemeAssemblyMemberValues) MemberwiseClone();
    public bool SameValues(KsProcgenThemeAssemblyMemberValues? other) => other != null && Id == other.Id && Entity == other.Entity &&
        UseBinding == other.UseBinding && Binding == other.Binding && Minimum == other.Minimum && Maximum == other.Maximum &&
        Role == other.Role && Movement == other.Movement && Footprint == other.Footprint && Turns == other.Turns &&
        Rotation == other.Rotation && LocalTurn == other.LocalTurn && RequiresApproach == other.RequiresApproach && Landing == other.Landing;

    public bool ValidFields() => KsProcgenThemeAssemblyValues.ValidId(Id) && Entity != null && Entity.Length <= 256 &&
        Binding != null && Binding.Length <= 128 && (UseBinding ? KsProcgenThemeAssemblyValues.ValidId(Binding) : !string.IsNullOrWhiteSpace(Entity)) &&
        Minimum >= 0 && Maximum is >= 1 and <= 16 && Minimum <= Maximum && Enum.IsDefined(Role) && Enum.IsDefined(Movement) &&
        Enum.IsDefined(Rotation) && LocalTurn is >= 0 and <= 3 && TryCells(Footprint, out var footprint) && footprint.Contains(Vector2i.Zero) && TryTurns(Turns, out _) &&
        Landing != null && (Landing.Length == 0 || TryCells(Landing, out var cells, maximumCoordinate: 9) && cells.Count == 1);

    public KsProcgenAssemblyMember Build()
    {
        TryCells(Footprint, out var cells); TryTurns(Turns, out var turns);
        Vector2i? landing = null;
        if (Landing.Length != 0 && TryCells(Landing, out var approach, maximumCoordinate: 9)) landing = approach[0];
        return new()
        {
            Id = Id, Entity = UseBinding ? null : Entity, Binding = UseBinding ? Binding : null,
            MinimumCount = Minimum, MaximumCount = Maximum, Role = Role, Movement = Movement, Footprint = cells,
            AllowedQuarterTurns = turns, RotationMode = Rotation, LocalQuarterTurns = LocalTurn,
            RequiresInteractionApproach = RequiresApproach, ApproachLanding = landing,
        };
    }

    public static bool TryCells(string? text, out List<Vector2i> cells, int maximumCoordinate = 8)
    {
        cells = new();
        if (string.IsNullOrWhiteSpace(text) || text.Length > 512) return false;
        var entries = text.Split(';');
        if (entries.Length is < 1 or > 16) return false;
        foreach (var entry in entries)
        {
            var pair = entry.Split(',');
            if (pair.Length != 2 || !int.TryParse(pair[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var x) ||
                !int.TryParse(pair[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var y) ||
                x < -maximumCoordinate || x > maximumCoordinate || y < -maximumCoordinate || y > maximumCoordinate) return false;
            cells.Add(new(x, y));
        }
        return cells.Distinct().Count() == cells.Count;
    }

    private static bool TryTurns(string? text, out List<int> turns)
    {
        turns = new();
        if (string.IsNullOrWhiteSpace(text) || text.Length > 32) return false;
        var entries = text.Split(';');
        if (entries.Length is < 1 or > 4) return false;
        foreach (var entry in entries)
        {
            if (!int.TryParse(entry, NumberStyles.Integer, CultureInfo.InvariantCulture, out var turn) || turn is < 0 or > 3) return false;
            turns.Add(turn);
        }
        return turns.Distinct().Count() == turns.Count;
    }
}

[Serializable, NetSerializable, DataDefinition]
public sealed partial class KsProcgenThemeAssemblyRelationValues
{
    [DataField] public string Id = "Relation";
    [DataField] public string Subject = string.Empty;
    [DataField] public KsProcgenRelationKind Kind = KsProcgenRelationKind.AdjacentTo;
    [DataField] public string Target = string.Empty;
    [DataField] public KsProcgenRelationSeverity Severity;
    [DataField] public int MinimumDistance = 1;
    [DataField] public int MaximumDistance = 4;
    [DataField] public string Slot = string.Empty;
    [DataField] public string Container = string.Empty;
    [DataField] public KsProcgenApproachPolicy Approach;

    public KsProcgenThemeAssemblyRelationValues Copy() => (KsProcgenThemeAssemblyRelationValues) MemberwiseClone();
    public bool SameValues(KsProcgenThemeAssemblyRelationValues? other) => other != null && Id == other.Id && Subject == other.Subject &&
        Kind == other.Kind && Target == other.Target && Severity == other.Severity && MinimumDistance == other.MinimumDistance &&
        MaximumDistance == other.MaximumDistance && Slot == other.Slot && Container == other.Container && Approach == other.Approach;
    public bool ValidFields() => KsProcgenThemeAssemblyValues.ValidId(Id) && KsProcgenThemeAssemblyValues.ValidMemberReference(Subject) &&
        Target != null && Target.Length <= 131 && Slot != null && Slot.Length <= 128 && Container != null && Container.Length <= 128 &&
        !Target.Any(char.IsControl) && !Slot.Any(char.IsControl) && !Container.Any(char.IsControl) &&
        Enum.IsDefined(Kind) && Enum.IsDefined(Severity) && Enum.IsDefined(Approach) &&
        MinimumDistance is >= 0 and <= 64 && MaximumDistance >= MinimumDistance && MaximumDistance <= 64;
    public KsProcgenAssemblyRelation Build() => new()
    {
        Id = Id, Subject = Subject, Kind = Kind, Target = Target.Length == 0 ? null : Target, Severity = Severity,
        MinimumDistance = MinimumDistance, MaximumDistance = MaximumDistance, Slot = Slot.Length == 0 ? null : Slot,
        ContainerId = Container.Length == 0 ? null : Container, ApproachPolicy = Approach,
    };
}

[Serializable, NetSerializable, DataDefinition]
public sealed partial class KsProcgenThemeAssemblyCoreValues
{
    public const int MaximumMembers = 16;
    public const int MaximumRelations = 32;
    [DataField] public string Id = "Base";
    [DataField] public string Anchor = "Member";
    [DataField] public List<KsProcgenThemeAssemblyMemberValues> Members = new() { new() };
    [DataField] public List<KsProcgenThemeAssemblyRelationValues> Relations = new();
    public KsProcgenThemeAssemblyCoreValues Copy() => new()
    {
        Id = Id, Anchor = Anchor,
        Members = Members is { Count: <= MaximumMembers } ? Members.Select(value => value?.Copy()!).ToList() : null!,
        Relations = Relations is { Count: <= MaximumRelations } ? Relations.Select(value => value?.Copy()!).ToList() : null!,
    };
    public bool ValidFields() => KsProcgenThemeAssemblyValues.ValidId(Id) && KsProcgenThemeAssemblyValues.ValidMemberReference(Anchor) &&
        Members is { Count: > 0 and <= MaximumMembers } && Members.All(value => value != null && value.ValidFields()) &&
        Members.Select(value => value.Id).Distinct(StringComparer.Ordinal).Count() == Members.Count &&
        Relations is { Count: <= MaximumRelations } && Relations.All(value => value != null && value.ValidFields()) &&
        Relations.Select(value => value.Id).Distinct(StringComparer.Ordinal).Count() == Relations.Count;
    public bool SameValues(KsProcgenThemeAssemblyCoreValues? other) => other != null && Id == other.Id && Anchor == other.Anchor &&
        Members is { Count: <= MaximumMembers } && other.Members is { Count: <= MaximumMembers } && Members.Count == other.Members.Count &&
        Members.Zip(other.Members).All(pair => pair.First != null && pair.First.SameValues(pair.Second)) &&
        Relations is { Count: <= MaximumRelations } && other.Relations is { Count: <= MaximumRelations } && Relations.Count == other.Relations.Count &&
        Relations.Zip(other.Relations).All(pair => pair.First != null && pair.First.SameValues(pair.Second));
    public KsProcgenAssemblyVariant Build() => new()
    {
        Id = Id, AnchorMember = Anchor, Members = Members.Select(value => value.Build()).ToList(),
        Relations = Relations.Select(value => value.Build()).ToList(),
    };
}

/// <summary>Bounded form data for complete relational cores; native compilation remains authoritative.</summary>
[Serializable, NetSerializable, DataDefinition]
public sealed partial class KsProcgenThemeAssemblyValues
{
    public const int MaximumAssemblies = 4;
    public const int MaximumCores = 4;
    [DataField] public int SchemaVersion = 1;
    [DataField] public string Id = "Assembly";
    [DataField] public List<KsProcgenThemeAssemblyCoreValues> Cores = new() { new() };
    public static bool ValidId(string? value) => value != null && value.Length is > 0 and <= 128 &&
        value.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');
    public static bool ValidMemberReference(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 131 &&
        value.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '/');
    public KsProcgenThemeAssemblyValues Copy() => new()
    {
        SchemaVersion = SchemaVersion, Id = Id,
        Cores = Cores is { Count: <= MaximumCores } ? Cores.Select(value => value?.Copy()!).ToList() : null!,
    };
    public bool ValidFields() => SchemaVersion == 1 && ValidId(Id) && Cores is { Count: > 0 and <= MaximumCores } &&
        Cores.All(value => value != null && value.ValidFields()) && Cores[0].Id == "Base" &&
        Cores.Select(value => value.Id).Distinct(StringComparer.Ordinal).Count() == Cores.Count &&
        Cores.SelectMany(core => core.Members).Where(member => member.UseBinding).Select(member => member.Binding)
            .Distinct(StringComparer.Ordinal).Count() <= KsProcgenThemeFurnishingValues.MaximumBindings;
    public bool SameValues(KsProcgenThemeAssemblyValues? other) => other != null && SchemaVersion == other.SchemaVersion && Id == other.Id &&
        Cores is { Count: <= MaximumCores } && other.Cores is { Count: <= MaximumCores } && Cores.Count == other.Cores.Count &&
        Cores.Zip(other.Cores).All(pair => pair.First != null && pair.First.SameValues(pair.Second));
    public KsProcgenAssemblySpec BuildAssembly()
    {
        var core = Cores[0].Build();
        return new() { AnchorMember = core.AnchorMember, Members = core.Members, Relations = core.Relations,
            Variants = Cores.Skip(1).Select(value => value.Build()).ToList() };
    }
    public KsProcgenThemeAssemblyChoice Choice() => new(Id,
        Cores.SelectMany(core => core.Members).Where(member => member.UseBinding).Select(member => member.Binding)
            .Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray(), Cores[0].Members.Count, Cores.Count);
}
