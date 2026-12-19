using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Preferences;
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

    /// <summary>
    ///     The profile a copy is made from: the same one, unless its species is one these rules replace, which becomes
    ///         the fallback species with the character's name. The server's copies and the lobby window's preview both
    ///         ask this, so they agree.
    /// </summary>
    public HumanoidCharacterProfile ApplySpeciesFallback(HumanoidCharacterProfile profile)
    {
        if (FallbackSpecies is not { } fallback || !ReplacedSpecies.Contains(profile.Species))
            return profile;

        return HumanoidCharacterProfile.DefaultWithSpecies(fallback, profile.Sex == Sex.Unsexed ? Sex.Male : profile.Sex)
            .WithName(profile.Name);
    }
}
