using Robust.Shared.Audio;

namespace Content.Shared._KS14.Extraction.Deployment;

/// <summary>
///     What one fixture's charged use is made of, read off its component by <see cref="KsRaidChargedUseSystem{TComp,TDoAfterEvent}"/>.
/// </summary>
/// <param name="Delay">How long the user holds on before the use completes.</param>
/// <param name="DistanceThreshold">How far the user may be from the fixture while holding on; null for any distance.</param>
/// <param name="ChargeSound">Played to everyone near when the use starts.</param>
/// <param name="RefuseSound">Played to the user when the fixture refuses them, unless the refusal names its own.</param>
/// <param name="ChargingMessage">Shown to everyone near when the use starts; takes <c>$user</c>.</param>
public readonly record struct KsRaidChargedUse(
    TimeSpan Delay,
    float? DistanceThreshold,
    SoundSpecifier? ChargeSound,
    SoundSpecifier? RefuseSound,
    LocId ChargingMessage);
