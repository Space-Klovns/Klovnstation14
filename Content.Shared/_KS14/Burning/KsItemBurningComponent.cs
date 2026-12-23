using Content.Shared.Damage;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Burning;

/// <summary>
///     An item slowly burning away, like one dropped in lava. tgstation's <c>/datum/component/burning</c>: it takes
///         heat damage every second until it is reduced to ash, unless it is put out.
/// </summary>
[RegisterComponent, NetworkedComponent]
[AutoGenerateComponentPause]
[Access(typeof(KsItemBurningSystem))]
public sealed partial class KsItemBurningComponent : Component
{
    /// <summary>
    ///     Applied every <see cref="TickInterval"/>, to the item's own damage if it has any. tgstation burns 10 a second
    ///         with lava capping fire armour at 50%.
    /// </summary>
    [DataField]
    public DamageSpecifier Damage = new() { DamageDict = new() { { "Heat", 5 } } };

    [DataField]
    public TimeSpan TickInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     What is left to burn. Every tick takes away the total of <see cref="Damage"/>, and at zero the item turns to
    ///         ash, whether it has damage of its own or not. tgstation's default object integrity.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadOnly)]
    public float Integrity = 200f;

    /// <summary>
    ///     Fire stacks that splashes still have to take off before the item goes out, each counted as it would be off a
    ///         burning mob. Zero puts it out at any splash. Smothering it or leaving it in a pool works regardless.
    /// </summary>
    /// <remarks>
    ///     An item set on fire takes <c>klovn.burning.item_extinguish_stacks</c>; one that spawns burning keeps its own.
    /// </remarks>
    [DataField, ViewVariables(VVAccess.ReadOnly)]
    public float ExtinguishStacks = 0f;

    [DataField, AutoPausedField]
    public TimeSpan NextTick;

    [DataField]
    public EntProtoId Ash = "KsAsh";

    /// <summary>
    ///     Left behind instead of <see cref="Ash"/> by huge items.
    /// </summary>
    [DataField]
    public EntProtoId AshLarge = "KsAshLarge";

    /// <summary>
    ///     Dealt to a bare hand that grabs the item.
    /// </summary>
    [DataField]
    public DamageSpecifier TouchDamage = new() { DamageDict = new() { { "Heat", 5 } } };

    [DataField]
    public SoundSpecifier TouchSound = new SoundCollectionSpecifier("MeatLaserImpact");

    /// <summary>
    ///     Whether catching fire turned the item's collision wake off, to be turned back on once it is out. Without
    ///         it a resting item collides with nothing, a fire extinguisher's spray included.
    /// </summary>
    [ViewVariables]
    public bool DisabledCollisionWake;
}
