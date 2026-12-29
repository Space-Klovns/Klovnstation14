using Content.Shared._KS14.OverlayStains;

namespace Content.Client._KS14.OverlayStains;

/// <summary>
///     Stains this client predicted on an entity for something that is never re-predicted (the hit of its kept copy of its
///         own bullet), drawn with the entity's own until the server's arrive.
/// </summary>
/// <remarks>
///     Kept apart from the networked <see cref="StainedComponent"/>, which the next state would put back.
/// </remarks>
[RegisterComponent, Access(typeof(KsKeptPredictedStainsSystem))]
public sealed partial class KsKeptPredictedStainsComponent : Component
{
    [ViewVariables]
    public List<KsKeptPredictedStain> Stains = new();
}

/// <param name="Stain">The stain, as the server would apply it.</param>
/// <param name="ExpiresAt">The time after which the server's is taken never to be coming.</param>
public readonly record struct KsKeptPredictedStain(StainData Stain, TimeSpan ExpiresAt);
