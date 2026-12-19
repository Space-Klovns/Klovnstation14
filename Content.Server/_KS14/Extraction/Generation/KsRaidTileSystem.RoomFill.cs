namespace Content.Server._KS14.Extraction.Generation;

/// <summary>
///     A part of what a raid adds to its rooms, which a room's template may switch off (its ksFill).
/// </summary>
public enum KsRaidRoomPart : byte
{
    /// <summary>The opening population, strays and arrivals.</summary>
    Npcs,

    /// <summary>The zone's loot rolls.</summary>
    Loot,

    /// <summary>The zone's light rolls.</summary>
    Lights,

    /// <summary>Turrets, tripwires, hot rooms, breaches, security fixtures, the power plant and their lights.</summary>
    Hazards,

    /// <summary>Insertions, extractions, the response force's landing and relocation.</summary>
    Points,
}

public sealed partial class KsRaidTileSystem
{
    /// <summary>
    ///     Whether the raid may add <paramref name="part"/> to the room: true unless its template switches it off. The
    ///         one place every stage asks.
    /// </summary>
    public static bool RoomTakes(KsRaidRoom room, KsRaidRoomPart part)
    {
        if (room.Fill is not { } fill)
            return true;

        return part switch
        {
            KsRaidRoomPart.Npcs => fill.Npcs,
            KsRaidRoomPart.Loot => fill.Loot,
            KsRaidRoomPart.Lights => fill.Lights,
            KsRaidRoomPart.Hazards => fill.Hazards,
            KsRaidRoomPart.Points => fill.Points,
            _ => true,
        };
    }

    /// <summary>
    ///     Adds to <paramref name="reserved"/> every tile of the bounds of each room that does not take
    ///         <paramref name="part"/>, and the ring of tiles around them (its walls and doors), so nothing of that part
    ///         stands in it, hangs on its walls or blocks its door. Adds nothing when every room takes it.
    /// </summary>
    public static void ReserveRoomsWithout(KsRaidMapComponent raidMapComponent, KsRaidRoomPart part, HashSet<Vector2i> reserved)
    {
        foreach (var room in raidMapComponent.Rooms)
        {
            if (RoomTakes(room, part))
                continue;

            // Inclusive: the dungeon's room bounds hold its first and last tiles.
            var bounds = room.Bounds;
            for (var x = bounds.Left - 1; x <= bounds.Right + 1; x++)
            {
                for (var y = bounds.Bottom - 1; y <= bounds.Top + 1; y++)
                {
                    reserved.Add(new Vector2i(x, y));
                }
            }
        }
    }
}
