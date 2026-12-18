using Content.Shared.Humanoid.Prototypes;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Manager.Attributes;

namespace Content.Shared._KS14.Minigames.CharacterCopy;

/// <summary>How a minigame copies a player's character: which species it cannot use as they are.</summary>
[DataDefinition]
public sealed partial class KsCharacterCopyRules
{
    /// <summary>Species that are copied as <see cref="FallbackSpecies"/> instead.</summary>
    [DataField]
    public List<ProtoId<SpeciesPrototype>> ReplacedSpecies = new();

    /// <summary>The species a replaced species is copied as; the character's name is kept. Null replaces nothing.</summary>
    [DataField]
    public ProtoId<SpeciesPrototype>? FallbackSpecies;
}
