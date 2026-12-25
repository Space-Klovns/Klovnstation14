using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Mapping;

/// <summary>Curated entity groups displayed alongside the mapping prototype tree.</summary>
[Prototype]
public sealed partial class KsMappingFolderPrototype : IPrototype
{
    [IdDataField] public string ID { get; private set; } = default!;
    [DataField(required: true)] public LocId Name;
    [DataField] public string? Parent;
    [DataField] public List<EntProtoId> Entities = [];
}

