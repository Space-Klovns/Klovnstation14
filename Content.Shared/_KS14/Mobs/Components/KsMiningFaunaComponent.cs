using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Mobs.Components;

/// <summary>
///     Marks lavaland and asteroid fauna, megafauna included, for weapons made to kill them.
///         tgstation's <c>MOB_MINING</c> biotype.
/// </summary>
/// <seealso cref="Damage.Bonus.KsBonusDamageComponent"/>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsMiningFaunaComponent : Component;
