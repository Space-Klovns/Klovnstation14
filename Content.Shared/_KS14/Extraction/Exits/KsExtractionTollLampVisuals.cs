using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Exits;

/// <summary>
///     The sprite layer the toll gate's lamp colours.
/// </summary>
public static class KsExtractionTollLampLayers
{
    public const string Lamp = "lamp";
}

/// <summary>
///     What a toll gate's lamp shows. Appearance data the server sets and the sprite follows.
/// </summary>
[Serializable, NetSerializable]
public enum KsExtractionTollLampVisuals : byte
{
    State,

    /// <summary>
    ///     The <see cref="Color"/> of the state, for the lamp layer (<see cref="KsExtractionTollLampLayers.Lamp"/>).
    /// </summary>
    Color,
}

/// <summary>
///     Who nearby the gate would let through.
/// </summary>
[Serializable, NetSerializable]
public enum KsExtractionTollLampState : byte
{
    /// <summary>
    ///     Nobody nearby, or nobody nearby can pay.
    /// </summary>
    Amber,

    /// <summary>
    ///     Some of those nearby can pay, and not all.
    /// </summary>
    Blue,

    /// <summary>
    ///     Everyone nearby can pay.
    /// </summary>
    Green,
}
