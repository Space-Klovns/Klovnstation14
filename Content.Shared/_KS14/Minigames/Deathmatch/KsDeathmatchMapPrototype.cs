using Robust.Shared.Localization;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared._KS14.Minigames.Deathmatch;

/// <summary>An arena a deathmatch can be played in.</summary>
[Prototype]
public sealed partial class KsDeathmatchMapPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public LocId Name;

    [DataField(required: true)]
    public LocId Description;

    /// <summary>The map file loaded for a match; it must hold spawn points.</summary>
    [DataField(required: true)]
    public ResPath MapPath;

    /// <summary>The loadouts players can pick from on this map.</summary>
    [DataField(required: true)]
    public List<ProtoId<KsDeathmatchLoadoutPrototype>> Loadouts = new();

    [DataField]
    public int MinPlayers = 2;

    [DataField]
    public int MaxPlayers = 8;

    /// <summary>How long a match lasts before it ends as a draw.</summary>
    [DataField]
    public TimeSpan TimeLimit = TimeSpan.FromMinutes(8);
}
