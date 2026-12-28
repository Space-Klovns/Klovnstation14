using Content.Shared.Damage;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Lava;

/// <summary>
///     Oops, all hardcoded.
/// </summary>
[RegisterComponent, NetworkedComponent]
[Access(typeof(KsLavaSystem))]
public sealed partial class KsLavaComponent : Component
{
    [DataField(required: true)]
    public DamageSpecifier Damage = null!;

    /// <summary>
    ///     Dealt once to an item as it catches fire. tgstation's <c>fire_act</c> at lava temperature, halved by the
    ///         50% fire armour lava leaves items.
    /// </summary>
    [DataField]
    public DamageSpecifier ItemIgniteDamage = new() { DamageDict = new() { { "Heat", 10 } } };

    [DataField]
    public TimeSpan KnockdownDuration = TimeSpan.Zero;

    [DataField]
    public TimeSpan SinkDuration = TimeSpan.FromSeconds(0.5f);
}
