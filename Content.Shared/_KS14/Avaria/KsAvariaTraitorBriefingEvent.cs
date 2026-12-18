using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Avaria;

/// <summary>Sent only to the selected agent; formatted in that client's language.</summary>
[Serializable, NetSerializable]
public sealed class KsAvariaTraitorBriefingEvent(string? code, bool implant) : EntityEventArgs
{
    public readonly string? Code = code;
    public readonly bool Implant = implant;
}
