namespace Content.Client._KS14.Weapons.Melee;

/// <summary>
/// On the visual of a weapon that is out: whose it is, where it points and until when.
/// </summary>
/// <seealso cref="KsHoldOutMeleeSystem"/>
[RegisterComponent, UnsavedComponent]
[Access(typeof(KsHoldOutMeleeSystem))]
public sealed partial class KsHeldOutVisualComponent : Component
{
    /// <summary>
    /// The weapon this is a picture of.
    /// </summary>
    [ViewVariables]
    public EntityUid WeaponUid;

    [ViewVariables]
    public EntityUid UserUid;

    /// <summary>
    /// Where the latest attack pointed.
    /// </summary>
    [ViewVariables]
    public Angle Target;

    /// <summary>
    /// Where the weapon points now, turning towards <see cref="Target"/>.
    /// </summary>
    [ViewVariables]
    public Angle Current;

    /// <summary>
    /// When the draw-out animation ends and the system takes over the pose, in real time.
    /// </summary>
    [ViewVariables]
    public TimeSpan Drawn;

    /// <summary>
    /// When the weapon is put away, or, while fading, when the visual is deleted, in real time.
    /// </summary>
    [ViewVariables]
    public TimeSpan Expires;

    [ViewVariables]
    public bool Fading;
}
