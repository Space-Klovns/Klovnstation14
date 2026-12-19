using System.Collections.Generic;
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

    /// <summary>A player count meaning "no cap", shown to players as ∞.</summary>
    public const int UnlimitedPlayers = int.MaxValue;

    /// <summary>Players a lobby holds; unlimited unless set. The type or the host's player limit may lower it.</summary>
    [DataField]
    public int MaxPlayers = UnlimitedPlayers;

    /// <summary>The caps the host may pick besides none; empty hides the option.</summary>
    [DataField]
    public List<int> PlayerLimits = new() { 2, 4, 6, 8, 10, 12, 16, 24, 32 };

    /// <summary>The countdown once enough members are ready.</summary>
    [DataField]
    public TimeSpan StartCountdown = TimeSpan.FromSeconds(30);

    /// <summary>The countdown when nearly everyone is ready or the host presses Start; a longer one is cut to it.</summary>
    [DataField]
    public TimeSpan ShortStartCountdown = TimeSpan.FromSeconds(5);

    /// <summary>The share of members, in percent, that must be ready for the countdown to start.</summary>
    [DataField]
    public int ReadyPercent = 50;

    /// <summary>The share of members, in percent, ready at which the countdown is cut short.</summary>
    [DataField]
    public int HurryPercent = 90;

    /// <summary>How long a lobby stays open after the game ends.</summary>
    [DataField]
    public TimeSpan EndDelay = TimeSpan.FromSeconds(2.5);

    /// <summary>How long a lobby may sit unstarted before it closes.</summary>
    [DataField]
    public TimeSpan IdleTimeout = TimeSpan.FromSeconds(600);

    /// <summary>How long a player must wait to create another lobby of this type, counted from the moment they created one; zero is none.</summary>
    [DataField]
    public TimeSpan CreateCooldown;

    /// <summary>How many lobbies of this type may be open at once, in any phase; zero is no limit.</summary>
    [DataField]
    public int MaxLobbies;

    /// <summary>The server-only entity that holds a lobby's state; carries the type's own components.</summary>
    [DataField(required: true)]
    public EntProtoId LobbyEntity;

    /// <summary>How the type copies a player's character, for the types whose players get a copy of them.</summary>
    [DataField]
    public KsCharacterCopyRules CharacterCopy = new();
}
