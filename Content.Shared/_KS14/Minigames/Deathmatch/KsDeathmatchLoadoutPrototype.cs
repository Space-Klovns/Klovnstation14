using Robust.Shared.Localization;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Minigames.Deathmatch;

/// <summary>What a deathmatch player starts a match wearing and carrying.</summary>
[Prototype]
public sealed partial class KsDeathmatchLoadoutPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public LocId Name;

    [DataField(required: true)]
    public LocId Description;

    [DataField(required: true)]
    public ProtoId<StartingGearPrototype> Gear;
}
