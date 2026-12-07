using System.Linq;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Procedural.Editor;

[Serializable, NetSerializable, DataDefinition]
public sealed partial class KsProcgenThemeGroupValues
{
    [DataField] public string Id = "Group";
    [DataField] public string Assembly = string.Empty;
    [DataField] public float Weight = 1f;
    [DataField] public int MinimumCount;
    [DataField] public Dictionary<string, string> Bindings = new(StringComparer.Ordinal);

    public KsProcgenThemeGroupValues Copy() => new()
    {
        Id = Id, Assembly = Assembly, Weight = Weight, MinimumCount = MinimumCount,
        Bindings = Bindings is { Count: <= KsProcgenThemeFurnishingValues.MaximumBindings } ? new(Bindings, StringComparer.Ordinal) : null!,
    };

    public bool ValidFields(bool enabled) => Id != null && Id.Length <= 128 && Assembly != null && Assembly.Length <= 256 &&
        float.IsFinite(Weight) && Weight is >= 0f and <= 1_000_000f && MinimumCount is >= 0 and <= 64 &&
        Bindings is { Count: <= KsProcgenThemeFurnishingValues.MaximumBindings } &&
        Bindings.All(pair => pair.Key != null && pair.Key.Length <= 128 && pair.Value != null && pair.Value.Length <= 256) &&
        (!enabled || KsProcgenAreaNormalizer.ValidId(Id) && Assembly.Length != 0 && (MinimumCount == 0 || Weight > 0f) &&
            Bindings.All(pair => KsProcgenAreaNormalizer.ValidId(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value)));

    public bool SameValues(KsProcgenThemeGroupValues? other) => other != null && Id == other.Id && Assembly == other.Assembly &&
        Weight.Equals(other.Weight) && MinimumCount == other.MinimumCount &&
        Bindings is { Count: <= KsProcgenThemeFurnishingValues.MaximumBindings } &&
        other.Bindings is { Count: <= KsProcgenThemeFurnishingValues.MaximumBindings } && Bindings.Count == other.Bindings.Count &&
        Bindings.All(pair => other.Bindings.TryGetValue(pair.Key, out var value) && pair.Value == value);
}

/// <summary>Author a coherent pack from complete loaded or local assembly cores, never independent member samples.</summary>
[Serializable, NetSerializable, DataDefinition]
public sealed partial class KsProcgenThemeFurnishingValues
{
    public const string PackId = "EditorFurnishings";
    public const int MaximumGroups = 16;
    public const int MaximumBindings = 16;
    public const int MaximumTags = 16;
    public const int MaximumArrangements = 8;
    [DataField] public bool Enabled;
    [DataField] public List<KsProcgenThemeGroupValues> Groups = new();
    [DataField] public List<string> ActivityTags = new();
    [DataField] public List<KsProcgenThemeArrangementValues> Arrangements = new();
    [DataField] public List<KsProcgenThemeAssemblyValues> Assemblies = new();

    public KsProcgenThemeFurnishingValues Copy() => new()
    {
        Enabled = Enabled,
        Groups = Groups is { Count: <= MaximumGroups } ? Groups.Select(group => group?.Copy()!).ToList() : null!,
        Arrangements = Arrangements is { Count: <= MaximumArrangements } ? Arrangements.Select(value => value?.Copy()!).ToList() : null!,
        Assemblies = Assemblies is { Count: <= KsProcgenThemeAssemblyValues.MaximumAssemblies } ? Assemblies.Select(value => value?.Copy()!).ToList() : null!,
        ActivityTags = ActivityTags is { Count: <= MaximumTags } ? new(ActivityTags) : null!,
    };

    public bool ValidFields() => Assemblies is { Count: <= KsProcgenThemeAssemblyValues.MaximumAssemblies } &&
        Assemblies.All(value => value != null && value.ValidFields()) &&
        Assemblies.Select(value => value.Id).Distinct(StringComparer.Ordinal).Count() == Assemblies.Count &&
        Arrangements is { Count: <= MaximumArrangements } &&
        Arrangements.All(value => value != null && value.ValidFields()) &&
        Arrangements.Select(value => value.Id).Distinct(StringComparer.Ordinal).Count() == Arrangements.Count &&
        !Arrangements.Any(arrangement => Assemblies.Any(assembly => assembly.Id == arrangement.Id)) &&
        Groups is { Count: <= MaximumGroups } && Groups.All(group => group != null && group.ValidFields(Enabled)) &&
        ActivityTags is { Count: <= MaximumTags } && ActivityTags.All(tag => !string.IsNullOrWhiteSpace(tag) && tag.Length <= 128 && !tag.Any(char.IsControl)) &&
        (!Enabled || Groups.Count != 0 && Groups.Any(group => group.Weight > 0f) &&
            Groups.Select(group => group.Id).Distinct(StringComparer.Ordinal).Count() == Groups.Count);

    public bool SameValues(KsProcgenThemeFurnishingValues? other) => other != null && Enabled == other.Enabled &&
        Groups is { Count: <= MaximumGroups } && other.Groups is { Count: <= MaximumGroups } && Groups.Count == other.Groups.Count &&
        Groups.Zip(other.Groups).All(pair => pair.First != null && pair.First.SameValues(pair.Second)) &&
        Arrangements is { Count: <= MaximumArrangements } && other.Arrangements is { Count: <= MaximumArrangements } && Arrangements.Count == other.Arrangements.Count &&
        Arrangements.Zip(other.Arrangements).All(pair => pair.First != null && pair.First.SameValues(pair.Second)) &&
        Assemblies is { Count: <= KsProcgenThemeAssemblyValues.MaximumAssemblies } && other.Assemblies is { Count: <= KsProcgenThemeAssemblyValues.MaximumAssemblies } && Assemblies.Count == other.Assemblies.Count &&
        Assemblies.Zip(other.Assemblies).All(pair => pair.First != null && pair.First.SameValues(pair.Second)) &&
        ActivityTags is { Count: <= MaximumTags } && other.ActivityTags is { Count: <= MaximumTags } && ActivityTags.SequenceEqual(other.ActivityTags);

    public KsProcgenEntityPackSpec BuildPack() => new()
    {
        ActivityTags = new(ActivityTags),
        Assemblies = Groups.Select(group => new KsProcgenAssemblyReference
        {
            Id = group.Id, Assembly = group.Assembly, Weight = group.Weight, MinimumCount = group.MinimumCount,
            Bindings = new(group.Bindings, StringComparer.Ordinal),
        }).ToList(),
    };
}

[Serializable, NetSerializable]
public sealed record KsProcgenThemeAssemblyChoice(string Id, string[] Bindings, int Members, int Variants);
