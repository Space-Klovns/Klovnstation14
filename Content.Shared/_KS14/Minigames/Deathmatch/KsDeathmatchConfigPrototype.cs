using Robust.Shared.Localization;
using Content.Shared.Humanoid.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Minigames.Deathmatch;

/// <summary>Settings that apply to every deathmatch, whatever the map.</summary>
[Prototype]
public sealed partial class KsDeathmatchConfigPrototype : IPrototype
{
    /// <summary>The config a match reads.</summary>
    public static readonly ProtoId<KsDeathmatchConfigPrototype> DefaultId = "KsDeathmatch";

    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>Species that cannot live in an arena's air; their clones use <see cref="FallbackSpecies"/>.</summary>
    [DataField]
    public List<ProtoId<SpeciesPrototype>> ReplacedSpecies = new();

    /// <summary>The species a replaced species is cloned as. The character's name is kept.</summary>
    [DataField(required: true)]
    public ProtoId<SpeciesPrototype> FallbackSpecies;
}
