using Robust.Shared.Map;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Devices;

/// <summary>
///     Which extraction points a beacon locator looks for.
/// </summary>
[Serializable, NetSerializable]
public enum KsRaidPinpointerMode : byte
{
    /// <summary>
    ///     Only points that ask nothing of whoever uses them (<c>KsExtractionPointComponent.Reliable</c>): the ones that
    ///         are always usable while the raid is open.
    /// </summary>
    Reliable,

    /// <summary>
    ///     Every live point, those with a condition too (a toll gate, a crate pad, a pod bay).
    /// </summary>
    Any,
}

/// <summary>
///     A live extraction point as a beacon locator is told of it: where it is, and whether it is a reliable one.
/// </summary>
[Serializable, NetSerializable]
public readonly record struct KsRaidLiveBeacon(MapCoordinates Coordinates, bool Reliable);
