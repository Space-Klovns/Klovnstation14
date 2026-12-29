using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Weapons.Ranged;

/// <summary>
///     Makes any gun held by this body scatter more while a player controls it, on top of what the gun does itself. An
///         NPC's aim is tuned elsewhere and is left alone.
/// </summary>
[RegisterComponent, NetworkedComponent]
[Access(typeof(KsUnsteadyAimSystem))]
public sealed partial class KsUnsteadyAimComponent : Component
{
    /// <summary>
    ///     Added to the spread of a steadied gun. Flat, as many guns have next to none to multiply.
    /// </summary>
    [DataField]
    public Angle ExtraMinAngle;

    /// <summary>
    ///     Added to the widest a gun can spread.
    /// </summary>
    [DataField]
    public Angle ExtraMaxAngle;

    /// <summary>
    ///     How many times more each shot widens the spread.
    /// </summary>
    [DataField]
    public float IncreaseMultiplier = 1f;

    /// <summary>
    ///     How many times faster the spread narrows again.
    /// </summary>
    [DataField]
    public float DecayMultiplier = 1f;
}
