namespace Content.Client.Atmos.Components;

/// <summary>
/// Burning corpses have states of their own.
/// </summary>
public sealed partial class FireVisualsComponent
{
    /// <summary>
    /// State shown while the mob is dead. Null keeps the living states.
    /// </summary>
    [DataField]
    public string? KsDeadState;

    /// <summary>
    /// Replaces <see cref="KsDeadState"/> above <see cref="FireStackAlternateState"/> stacks. Null keeps it.
    /// </summary>
    [DataField]
    public string? KsDeadAlternateState;
}
