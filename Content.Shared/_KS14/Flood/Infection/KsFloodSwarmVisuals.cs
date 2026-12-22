using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Flood.Infection;

/// <summary>
/// Whether a swarm shows its second, third and fourth member. Larger swarms look like four.
/// </summary>
[Serializable, NetSerializable]
public enum KsFloodSwarmVisuals : byte
{
    Second,
    Third,
    Fourth,
}
