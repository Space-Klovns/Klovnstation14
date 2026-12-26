using Content.Shared.Interaction;
using Content.Shared.Physics;
using Robust.Server.GameObjects;
using Robust.Shared.Physics;

namespace Content.Server._KS14.Raycast;

public sealed partial class RaycasterSystem : EntitySystem
{
    [Dependency] private PhysicsSystem _physics = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    public List<RaycastData> Raycast(Entity<BasicRaycasterComponent> ent, int amount, float angle, float distance)
    {
        var rayList = new List<RaycastData>();
        var xform = Transform(ent);
        var pos = _transform.ToMapCoordinates(xform.Coordinates);

        var rotation = _transform.GetWorldRotation(ent);

        amount = Math.Clamp(amount, 0, ent.Comp.MaxRaycastAmount);
        distance = Math.Clamp(distance,  0, ent.Comp.MaxRange);
        angle = Math.Clamp(angle,  0, ent.Comp.MaxAngle);

        var step = 0f;
        var nAngle = 0f;

        if (amount > 1)
            step = angle / (amount-1);

        for (int i = 0; i < amount; i++)
        {
            if (amount > 1)
                nAngle = -angle / 2 + step * i;

            var ray = new CollisionRay(pos.Position, (Angle.FromDegrees(nAngle) + rotation - Math.PI/2).ToVec(),(int) CollisionGroup.Opaque);
            var rayCastResults = _physics.IntersectRay(pos.MapId, ray, distance, ent, false);

            foreach (var rayCastResult in rayCastResults)
            {
                var name = MetaData(rayCastResult.HitEntity).EntityName;
                var rayData = new RaycastData(rayCastResult.HitEntity, name, rayCastResult.Distance);

                rayList.Add(rayData);
            }
        }

        return rayList;
    }
}
