using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Exits;

/// <summary>
///     What a toll gate's lamp shows. Appearance data the server sets and the sprite follows.
/// </summary>
[Serializable, NetSerializable]
public enum KsExtractionTollLampVisuals : byte
{
    State,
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
