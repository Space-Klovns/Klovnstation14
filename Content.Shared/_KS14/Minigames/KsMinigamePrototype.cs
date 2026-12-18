using Content.Shared._KS14.Minigames.CharacterCopy;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Minigames;

/// <summary>A kind of minigame ghosts can open a lobby for.</summary>
[Prototype]
public sealed partial class KsMinigamePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public LocId Name;

    [DataField(required: true)]
    public LocId Description;

    /// <summary>A glyph name from the tgui icon set.</summary>
    [DataField]
    public string? Icon;

    /// <summary>Players needed to start. The type may raise it with its settings.</summary>
    [DataField]
    public int MinPlayers = 2;

    /// <summary>Players a lobby holds. The type may lower it with its settings.</summary>
    [DataField]
    public int MaxPlayers = 16;

    /// <summary>How long a lobby stays open after the game ends.</summary>
    [DataField]
    public TimeSpan EndDelay = TimeSpan.FromSeconds(10);

    /// <summary>How long a lobby may sit unstarted before it closes.</summary>
    [DataField]
    public TimeSpan IdleTimeout = TimeSpan.FromSeconds(600);

    /// <summary>The server-only entity that holds a lobby's state; carries the type's own components.</summary>
    [DataField(required: true)]
    public EntProtoId LobbyEntity;

    /// <summary>How the type copies a player's character, for the types whose players get a copy of them.</summary>
    [DataField]
    public KsCharacterCopyRules CharacterCopy = new();
}
