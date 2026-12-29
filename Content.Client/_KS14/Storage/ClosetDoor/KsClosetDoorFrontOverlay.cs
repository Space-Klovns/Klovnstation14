using Robust.Client.Graphics;
using DrawDepth = Content.Shared.DrawDepth.DrawDepth;

namespace Content.Client._KS14.Storage.ClosetDoor;

/// <summary>
///     The door's front, while it's swung less than 90 degrees: drawn over mobs, as tgstation's
///         <c>ABOVE_MOB_LAYER</c>, so it swings out over whoever is opening it.
/// </summary>
public sealed partial class KsClosetDoorFrontOverlay(ShaderPrototype snapShader, ShaderPrototype snapUnshadedShader)
    : KsClosetDoorOverlay((int)DrawDepth.OverMobs, snapShader, snapUnshadedShader)
{
    protected override bool DrawsAt(float angle, bool animating, bool closing)
    {
        // At 0 while swinging, too: the sprite's own door is hidden until the swing is over, and a swing can start
        //     there, with nothing else to draw the door.
        return (angle > 0f || animating) && angle < KsClosetDoorSystem.BackFacingAngle;
    }

    protected override void DrawCloset(in DrawContext context, in DrawEntry entry)
    {
        DrawDoor(context, entry, entry.StorageVisuals.StateDoorClosed, KsClosetDoorFace.Front);
    }
}
