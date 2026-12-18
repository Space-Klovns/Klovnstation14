using Content.Shared._KS14.Minigames.Deathmatch;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Minigames.Deathmatch;

/// <summary>
///     Makes a minigame lobby a deathmatch, and holds the match's state: the arena, who is playing, and when the time
///         runs out.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(KsDeathmatchSystem))]
public sealed partial class KsDeathmatchComponent : Component
{
    [ViewVariables(VVAccess.ReadOnly)]
    public KsDeathmatchPhase Phase;

    /// <summary>The loaded arena map, while there is one.</summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid? Arena;

    /// <summary>The arena the match is played on, while there is one, for messages.</summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public ProtoId<KsDeathmatchMapPrototype>? Map;

    /// <summary>Everyone who entered the match, in the order they were dealt.</summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public List<KsDeathmatchEntry> Players = new();

    /// <summary>
    ///     An elimination happened since the last tick. The win check waits for the tick, so two players that die in
    ///         the same tick are judged together.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public bool EndCheckPending;

    /// <summary>When the match ends as a draw.</summary>
    [DataField, AutoPausedField]
    public TimeSpan EndsAt;
}

public enum KsDeathmatchPhase : byte
{
    /// <summary>The lobby is still gathering.</summary>
    Waiting,

    /// <summary>The match is running.</summary>
    Running,

    /// <summary>A winner or a draw is decided; the lobby closes after its end delay.</summary>
    Over,
}

/// <summary>One player of a match.</summary>
public sealed class KsDeathmatchEntry(NetUserId user, string name, EntityUid clone)
{
    public readonly NetUserId User = user;

    /// <summary>The character's name, for announcements.</summary>
    public readonly string Name = name;

    public readonly EntityUid Clone = clone;

    public bool Eliminated;

    /// <summary>The clone was alive when its player dropped out, and is deleted next tick unless someone holds it.</summary>
    public bool CloneDeletePending;
}
