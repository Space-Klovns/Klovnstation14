namespace Content.Shared._KS14.OverlayStains;

/// <summary>
///     Raised on an entity when a client predicts a stain on it that it is to show until the server's arrives. See
///         <see cref="StainSystem.PredictKeptStain"/>.
/// </summary>
[ByRefEvent]
public readonly record struct KsKeptStainPredictedEvent(StainData Stain);
