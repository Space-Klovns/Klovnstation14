using Content.Shared.Whitelist;

namespace Content.Shared.Explosion;

public sealed partial class ExplosionPrototype
{
    /// <summary>
    ///     What this explosion leaves undamaged, such as the walls an anti-personnel round shouldn't breach. Null spares
    ///         nothing.
    /// </summary>
    [DataField]
    public EntityWhitelist? KsSpared;

    /// <summary>
    ///     Exceptions to <see cref="KsSpared"/>: damaged even when they match it. Null makes no exceptions.
    /// </summary>
    [DataField]
    public EntityWhitelist? KsNotSpared;

    /// <summary>
    ///     Joules put at once into the temperature of each thing it reaches, per fire stack it gives
    ///         (<see cref="FireStacks"/>), whether or not that thing can burn. Most explosions heat nothing themselves and
    ///         leave it to the fire they start.
    /// </summary>
    [DataField]
    public float KsBodyHeatPerFireStack;

    /// <summary>
    ///     Joules put at once into each solution of each thing it reaches, puddles included, per fire stack it gives
    ///         (<see cref="FireStacks"/>). A thing with a temperature that <see cref="KsBodyHeatPerFireStack"/> went to gets
    ///         none, so a mob's blood isn't heated apart from its body, however much of the body heat its protection stopped.
    /// </summary>
    [DataField]
    public float KsSolutionHeatPerFireStack;

    /// <summary>
    ///     A body within this many tiles of where it went off is gibbed outright, whatever its health and armour. Zero gibs
    ///         nothing.
    /// </summary>
    [DataField]
    public float KsGibRadius;
}
