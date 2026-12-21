using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Flood;

/// <summary>
/// The destination is chosen at the entrance and validated again when the server completes the crawl.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class KsFloodVentTravelDoAfterEvent : DoAfterEvent
{
    [DataField]
    public NetEntity Exit;

    public KsFloodVentTravelDoAfterEvent(NetEntity exit)
    {
        Exit = exit;
    }

    public override DoAfterEvent Clone() => new KsFloodVentTravelDoAfterEvent(Exit);
}
