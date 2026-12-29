using Robust.Shared.GameStates;

namespace Content.Shared._KS14.ComplexShove;

/// <summary>
///     Someone kicked onto their side by a shove while down, or paralyzed by a slam into a wall, a table or someone
///         thrown into them (<see cref="KsShoveParalyzedSystem.ParalyzeBriefly"/>). Until they stand up again, more shoves can't paralyze
///         them, so the paralysis can be neither chained nor extended. The next shove makes them drop everything they
///         hold, once; after that, shoves only push them.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(KsShoveParalyzedSystem))]
public sealed partial class KsShoveParalyzedComponent : Component
{
    /// <summary>
    ///     Whether a shove has already made them drop what they hold.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool Disarmed;
}
