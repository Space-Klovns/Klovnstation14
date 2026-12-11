namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     What a solo NPC (<see cref="KsNpcSoloSystem"/>) may be due to do.
/// </summary>
public enum KsNpcSoloAction : byte
{
    /// <summary>
    ///     Take cover with a line of fire to a hostile in sight.
    /// </summary>
    Cover,

    /// <summary>
    ///     Give ground to a hostile that has closed in.
    /// </summary>
    FallBack,

    /// <summary>
    ///     Set up watching the way in, for a hostile lost far off.
    /// </summary>
    Ambush,
}
