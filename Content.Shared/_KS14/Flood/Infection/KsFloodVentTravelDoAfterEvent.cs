using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Flood.Infection;

/// <summary>
/// A form finished crawling through the vents. Do-afters are sent to everyone nearby, so this must not say
/// where the form comes out.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class KsFloodVentTravelDoAfterEvent : SimpleDoAfterEvent;
