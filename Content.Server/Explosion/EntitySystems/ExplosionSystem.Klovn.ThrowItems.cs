namespace Content.Server.Explosion.EntitySystems;

public sealed partial class ExplosionSystem
{
    /// <summary>
    ///     How much of an explosion's throw force an item flies at, in m/s.
    /// </summary>
    private const float KsItemThrowSpeedScale = 0.4f;

    /// <summary>
    ///     The fastest an explosion throws an item, in m/s: about a hard throw by hand.
    /// </summary>
    private const float KsMaxItemThrowSpeed = 10f;

    /// <summary>
    ///     How fast an explosion of <paramref name="throwForce"/> sends an item flying. The raw force, 10 * sqrt(intensity),
    ///         reaches 30 m/s for a grenade and more near a bigger bomb, which sends loose items skidding across a room in
    ///         an instant.
    /// </summary>
    private static float KsItemThrowSpeed(float throwForce)
    {
        return MathF.Min(throwForce * KsItemThrowSpeedScale, KsMaxItemThrowSpeed);
    }
}
