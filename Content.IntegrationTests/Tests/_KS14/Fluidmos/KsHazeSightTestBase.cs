#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Fluidmos.Vapor;
using Content.Shared._KS14.Fluidmos.Vapor;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using GridEntity = Robust.Shared.GameObjects.Entity<Content.Shared.Atmos.Components.GridAtmosphereComponent, Content.Shared.Atmos.Components.GasTileOverlayComponent, Robust.Shared.Map.Components.MapGridComponent, Robust.Shared.GameObjects.TransformComponent>;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     Rooms full of haze whose walls block sight, and eyes to look at them with.
/// </summary>
public abstract class KsHazeSightTestBase : KsVaporHazeTestBase
{
    protected static readonly EntProtoId Wall = "WallSolid";
    protected static readonly EntProtoId Window = "Window";
    protected static readonly EntProtoId Door = "Airlock";
    protected static readonly EntProtoId GlassDoor = "AirlockGlass";
    protected static readonly EntProtoId DiagonalWall = "WallSolidDiagonal";
    protected static readonly EntProtoId DockingDoor = "AirlockShuttle";

    protected static readonly Direction[] Directions = [Direction.North, Direction.East, Direction.South, Direction.West];

    /// <summary>
    ///     On the near half of the wall next to a room, tiles from the middle of it, and on that of whoever stands outside.
    /// </summary>
    protected const float OnWall = 3f - 0.4f;
    protected const float Outside = 5f;

    /// <param name="distance">Tiles from the middle of the room.</param>
    protected Task<Eye> CreateEye(GridEntity room, float distance, Vector2i direction)
    {
        return CreateEye(room, (Vector2)direction * distance);
    }

    /// <param name="offset">Tiles from the middle of the room.</param>
    protected async Task<Eye> CreateEye(GridEntity room, Vector2 offset)
    {
        var eye = new Eye();
        await Pair.Client.WaitPost(() =>
        {
            var place = Middle + new Vector2(0.5f, 0.5f) + offset;
            eye.Position = Pair.Client.System<SharedTransformSystem>().ToMapCoordinates(new EntityCoordinates(Pair.ToClientUid(room.Owner), place));
        });
        return eye;
    }

    /// <summary>
    ///     A room that can't be seen into, with something in the middle of some of its sides, full of haze.
    /// </summary>
    protected async Task<(GridEntity Room, EntityUid LastUid)> CreateHazyRoom(EntProtoId prototype, params Direction[] sides)
    {
        var room = await CreateWalledRoom();
        EntityUid lastUid = default;
        await Pair.Server.WaitPost(() =>
        {
            foreach (var side in sides)
            {
                lastUid = Replace(room, side.ToIntVec() * 3, prototype)!.Value;
            }
        });
        await FillWithHaze(room);
        return (room, lastUid);
    }

    /// <summary>
    ///     The usual room's walls don't block sight. These do.
    /// </summary>
    protected async Task<GridEntity> CreateWalledRoom()
    {
        var room = await CreateSeenRoom();
        await Pair.Server.WaitPost(() =>
        {
            for (var x = -3; x <= 3; x++)
            {
                for (var y = -3; y <= 3; y++)
                {
                    if (Math.Max(Math.Abs(x), Math.Abs(y)) == 3)
                        Replace(room, new Vector2i(x, y), Wall);
                }
            }
        });
        return room;
    }

    /// <summary>
    ///     Puts something in place of what is on a tile, or nothing.
    /// </summary>
    /// <param name="offset">Tiles from the middle of the room.</param>
    protected EntityUid? Replace(GridEntity room, Vector2i offset, EntProtoId? prototype, Angle angle = default)
    {
        foreach (var uid in Maps.GetAnchoredEntities(room.Owner, room.Comp3, Middle + offset).ToArray())
        {
            Pair.Server.EntMan.DeleteEntity(uid);
        }

        return prototype is { } other ? Spawn(room, other, Middle + offset, angle) : null;
    }

    protected async Task FillWithHaze(GridEntity room)
    {
        // Doors take a moment to settle.
        await Pair.RunTicksSync(5);
        await AddUnits(room, Middle, Red, 500f, 300);
        await RunHaze();
    }

    protected void ClearCorner(GridEntity room, Vector2i corner)
    {
        foreach (var offset in new[] { new Vector2i(corner.X * 3, corner.Y * 2), new Vector2i(corner.X * 2, corner.Y * 3), corner * 3 })
        {
            Replace(room, offset, prototype: null);
        }
    }

    protected async Task Turn(GridEntity room, int degrees)
    {
        await Pair.Server.WaitPost(() =>
        {
            Pair.Server.System<SharedTransformSystem>().SetWorldPositionRotation(room.Owner, new Vector2(degrees / 10f, 0f), Angle.FromDegrees(degrees));
        });
        await RunHaze();
    }

    /// <summary>
    ///     Replaces all haze on the client by some of a thickness of our choice, until the next tick.
    /// </summary>
    /// <param name="haze">By tiles from the middle of the room.</param>
    protected async Task SetShown(GridEntity room, params (Vector2i Offset, float Thickness)[] haze)
    {
        await Pair.Client.WaitPost(() =>
        {
            var chunks = Pair.Client.EntMan.GetComponent<KsVaporHazeFadeComponent>(Pair.ToClientUid(room.Owner)).Chunks;
            foreach (var fade in chunks.Values)
            {
                Array.Clear(fade.Shown);
            }

            foreach (var (offset, thickness) in haze)
            {
                var chunk = new KsVaporHazeChunk(KsVaporHazeChunk.GetIndex(Middle + offset));
                chunks[chunk.Index].Shown[chunk.GetTileIndex(Middle + offset)] = Color.Red.RGBA with { W = thickness };
            }
        });
    }
}
