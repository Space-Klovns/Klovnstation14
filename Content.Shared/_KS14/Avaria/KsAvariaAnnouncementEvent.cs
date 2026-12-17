using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Avaria;

/// <summary>Requests a localised Avaria announcement on each receiving client.</summary>
[Serializable, NetSerializable]
public sealed class KsAvariaAnnouncementEvent(string message) : EntityEventArgs
{
    public readonly string Message = message;
}
