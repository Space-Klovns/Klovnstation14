using System.Collections.Generic;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Minigames.Modifiers;

/// <summary>
///     One modifier a minigame type can offer. A shared prototype, so the client lists the same modifiers the server
///         validates without the server sending their definitions. What a modifier does lives in the components it puts
///         on the player's body (<see cref="PlayerComponents"/>) or the arena (<see cref="ArenaComponents"/>); this is
///         only the host-facing description, the slider, and the rules for picking them.
/// </summary>
[Prototype]
public sealed partial class KsMinigameModifierPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>The name shown to the host.</summary>
    [DataField(required: true)]
    public LocId Name;

    /// <summary>The description shown in the name's tooltip.</summary>
    [DataField(required: true)]
    public LocId Description;

    /// <summary>The minigame types that offer it.</summary>
    [DataField(required: true)]
    public List<ProtoId<KsMinigamePrototype>> Minigames = new();

    /// <summary>Null: an on/off toggle (stored value 1).</summary>
    [DataField]
    public KsMinigameModifierSlider? Slider;

    /// <summary>Cannot be selected together with these. Checked both ways.</summary>
    [DataField]
    public List<ProtoId<KsMinigameModifierPrototype>> Conflicts = new();

    /// <summary>Never picked by a Random modifier, and may stay selected beside one.</summary>
    [DataField]
    public bool RandomExempt;

    /// <summary>A Random modifier: at start it is replaced by (int)value random others. Its slider is the count.</summary>
    [DataField]
    public bool PicksRandom;

    /// <summary>Copied onto every player's body as it is spawned (ApplyToPlayer).</summary>
    [DataField]
    public ComponentRegistry PlayerComponents = new();

    /// <summary>Copied onto the type's arena entity once at start (ApplyToArena).</summary>
    [DataField]
    public ComponentRegistry ArenaComponents = new();

    /// <summary>Sort key in the list; ties by id.</summary>
    [DataField]
    public int Order;
}

/// <summary>How the host's slider scales a modifier's value, and how it is shown.</summary>
[DataDefinition, Serializable, NetSerializable]
public sealed partial class KsMinigameModifierSlider
{
    [DataField(required: true)]
    public float Min;

    [DataField(required: true)]
    public float Max;

    [DataField(required: true)]
    public float Step;

    [DataField(required: true)]
    public float Default;

    /// <summary>Fluent id with a $value argument: "x{ $value }", "{ $value } s", "{ $value }%".</summary>
    [DataField(required: true)]
    public LocId Format;
}
