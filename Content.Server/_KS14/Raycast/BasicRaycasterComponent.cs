using Content.Server._KS14.Packet;

namespace Content.Server._KS14.Raycast;

[RegisterComponent]
public sealed partial class BasicRaycasterComponent : Component
{
    [DataField]
    public int MaxRaycastAmount = 10;

    [DataField]
    public float MaxAngle = 90f;

    [DataField]
    public float MaxRange = 5f;
}

public sealed class RaycastData : IPacketSerializable
{
    private EntityUid Entity;

    public string Name;
    public float Range;

    public RaycastData(EntityUid entity, string name, float range)
    {
        Entity = entity;
        Name = name;
        Range = range;
    }

    public RaycastData(string name, float range)
    {
        Name = name;
        Range = range;
    }
}
