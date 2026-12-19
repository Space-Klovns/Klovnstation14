using Content.Shared.Roles;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Minigames;

/// <summary>Who picks an option's value.</summary>
[Serializable, NetSerializable]
public enum KsMinigameOptionScope : byte
{
    /// <summary>One value for the whole lobby, chosen by the host.</summary>
    Host,

    /// <summary>One value per member, chosen by that member.</summary>
    Player,
}

/// <summary>One allowed value of an option. Its name is formatted with <c>$value</c>.</summary>
/// <param name="Value">The stored value, compared as a string.</param>
/// <param name="PreviewGear">
///     For a player option that dresses the player's copy: the gear the lobby window shows their character wearing while
///         this is their choice.
/// </param>
[Serializable, NetSerializable]
public sealed record KsMinigameChoice(
    string Value,
    LocId Name,
    LocId? Description = null,
    ProtoId<StartingGearPrototype>? PreviewGear = null);

/// <summary>A setting a minigame type offers, for the host or for each player.</summary>
/// <param name="AllowRandom">Whether leaving the option unset (random) is allowed. Otherwise it defaults to the first choice.</param>
/// <param name="ShowInBrowser">Whether the chosen value is summarised in the lobby list.</param>
[Serializable, NetSerializable]
public sealed record KsMinigameOption(
    string Id,
    LocId Label,
    KsMinigameOptionScope Scope,
    List<KsMinigameChoice> Choices,
    bool AllowRandom = true,
    bool ShowInBrowser = false);
