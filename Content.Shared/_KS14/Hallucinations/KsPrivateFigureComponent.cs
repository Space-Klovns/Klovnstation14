namespace Content.Shared._KS14.Hallucinations;

/// <summary>
///     How a figure that one client spawned for itself behaves. It is shared only so that prototypes carrying it
///         load on the server, which never has one.
/// </summary>
[RegisterComponent]
public sealed partial class KsPrivateFigureComponent : Component
{
    /// <summary>
    ///     Vanishes once the player comes this close. Null means distance doesn't matter.
    /// </summary>
    [DataField]
    public float? VanishWithin;

    /// <summary>
    ///     Vanishes when the player tries to use, activate or pull it.
    /// </summary>
    [DataField]
    public bool VanishOnTouch = true;

    /// <summary>
    ///     Keeps turning to face the player.
    /// </summary>
    [DataField]
    public bool FacePlayer;
}
