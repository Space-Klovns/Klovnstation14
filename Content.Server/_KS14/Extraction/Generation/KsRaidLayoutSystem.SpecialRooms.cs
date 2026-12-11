using System.Diagnostics.CodeAnalysis;
using Content.Shared.Procedural;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Generation;

/// <summary>
///     What a raid decides before its dungeon is generated: which special rooms it asks the dungeon for, and, where
///         that hangs on them, the sectors' kinds.
/// </summary>
public sealed class KsRaidSpecialRoomPlan
{
    /// <summary>
    ///     Each sector's zone, drawn before the dungeon from the layout's own stream; null if the layout draws them.
    /// </summary>
    public int[]? ZoneOfSector;

    /// <summary>
    ///     The rooms the dungeon is asked for, in the theme's order.
    /// </summary>
    public readonly List<KsSpecialRoomRequest> Requests = new();

    /// <summary>
    ///     The raid's last attempt: a requested room the dungeon could not place or join is logged and done without,
    ///         rather than failing the raid.
    /// </summary>
    public bool GoOnWithout;
}

/// <summary>
///     What the dungeons recorded of their rooms, their room indices shifted to index every dungeon's rooms one after
///         another, as the layout is given them (<see cref="KsRaidLayoutSystem.FlattenRoomRecords"/>).
/// </summary>
public sealed class KsRaidDungeonRoomRecords
{
    public readonly Dictionary<int, ProtoId<DungeonRoomPrototype>> Prototypes = new();
    public readonly List<KsDungeonSpecialRoom> SpecialRooms = new();
    public readonly List<ProtoId<DungeonRoomPrototype>> Missing = new();
    public readonly HashSet<int> Unreachable = new();
}

public sealed partial class KsRaidLayoutSystem
{
    /// <summary>
    ///     Decides which of the theme's special rooms this raid has, before its dungeon. Only a theme that has special
    ///         rooms and ring zones draws anything here: the sectors' kinds, from <paramref name="random"/>, which the
    ///         layout then takes as drawn instead of drawing them itself, so the stream is the same either way.
    /// </summary>
    public bool TryPlanSpecialRooms(
        KsRaidThemePrototype theme,
        System.Random random,
        bool lastAttempt,
        [NotNullWhen(true)] out KsRaidSpecialRoomPlan? plan,
        [NotNullWhen(false)] out string? failure)
    {
        plan = new KsRaidSpecialRoomPlan { GoOnWithout = lastAttempt };
        failure = null;
        if (theme.SpecialRooms.Count == 0)
            return true;

        // A theme whose rings are broken is failed by the layout, with the reason, before it would draw.
        var ringZones = theme.HasRingZones() && theme.GetRingZonesProblem(SectorCount) == null;
        if (ringZones)
        {
            if (!TryDrawSectorZones(theme, random, out var zoneOfSector, out failure))
            {
                plan = null;
                return false;
            }

            plan.ZoneOfSector = zoneOfSector;
        }

        foreach (var specialRoom in theme.SpecialRooms)
        {
            if (!Holds(theme, specialRoom.When, plan.ZoneOfSector))
                continue;

            var region = !ringZones
                ? KsSpecialRoomRegion.Any
                : specialRoom.Ring == KsRaidRing.Belt ? KsSpecialRoomRegion.Belt : KsSpecialRoomRegion.Outer;
            plan.Requests.Add(new KsSpecialRoomRequest { Room = specialRoom.Room, Region = region });
        }

        return true;
    }

    private static bool Holds(KsRaidThemePrototype theme, KsRaidSpecialRoomCondition condition, int[]? zoneOfSector)
    {
        switch (condition)
        {
            case KsRaidSpecialRoomCondition.Turrets:
                if (theme.TurretControl == null)
                    return false;

                // Sectored: only the drawn kinds, the belt and the core have rooms this raid.
                if (zoneOfSector == null)
                    return theme.Zones.Exists(zone => zone.Turrets != null);

                foreach (var zone in zoneOfSector)
                {
                    if (zone >= 0 && theme.Zones[zone].Turrets != null)
                        return true;
                }

                return theme.Zones.Exists(zone => zone.Ring != KsRaidRing.Outer && zone.Turrets != null);
            default:
                return true;
        }
    }

    /// <summary>
    ///     What every dungeon recorded of its rooms, their indices shifted as in <see cref="FlattenCore"/>.
    /// </summary>
    public static KsRaidDungeonRoomRecords FlattenRoomRecords(List<Dungeon> dungeons)
    {
        var records = new KsRaidDungeonRoomRecords();
        var offset = 0;
        foreach (var dungeon in dungeons)
        {
            foreach (var (roomIndex, prototype) in dungeon.KsRoomPrototypes)
            {
                records.Prototypes[roomIndex + offset] = prototype;
            }

            foreach (var specialRoom in dungeon.KsSpecialRooms)
            {
                records.SpecialRooms.Add(specialRoom with { Room = specialRoom.Room + offset });
            }

            foreach (var roomIndex in dungeon.KsUnreachableRooms)
            {
                records.Unreachable.Add(roomIndex + offset);
            }

            records.Missing.AddRange(dungeon.KsMissingSpecialRooms);
            offset += dungeon.Rooms.Count;
        }

        return records;
    }

    /// <summary>
    ///     Gives each raid room the template it was placed from and what that lets the raid add to it.
    /// </summary>
    private void ApplyRoomRecords(List<KsRaidRoom> rooms, Dictionary<int, int> raidRoomOf, KsRaidDungeonRoomRecords records)
    {
        foreach (var (roomIndex, raidRoom) in raidRoomOf)
        {
            if (!records.Prototypes.TryGetValue(roomIndex, out var template))
                continue;

            var room = rooms[raidRoom];
            room.Template = template;
            room.Fill = ProtoMan.TryIndex(template, out var prototype) ? prototype.KsFill : null;
        }
    }

    /// <summary>
    ///     The raid rooms of the special rooms the dungeon placed, in its order. False, with the reason, if one the plan
    ///         asked for was not placed, or its door was joined to no corridor, or it cannot be walked to; on the last
    ///         attempt that is logged and the raid goes on without it.
    /// </summary>
    private bool TryGetSpecialRooms(
        KsRaidThemePrototype theme,
        KsRaidDungeonRoomRecords? records,
        KsRaidSpecialRoomPlan? plan,
        Dictionary<int, int> raidRoomOf,
        out List<int> specialRooms,
        [NotNullWhen(false)] out string? failure)
    {
        specialRooms = new List<int>();
        failure = null;
        if (records != null)
        {
            foreach (var specialRoom in records.SpecialRooms)
            {
                if (!records.Unreachable.Contains(specialRoom.Room) && raidRoomOf.TryGetValue(specialRoom.Room, out var raidRoom))
                    specialRooms.Add(raidRoom);
            }
        }

        if (plan == null)
            return true;

        foreach (var request in plan.Requests)
        {
            if (GetSpecialRoomProblem(request.Room, records, raidRoomOf) is not { } problem)
                continue;

            if (!plan.GoOnWithout)
            {
                failure = problem;
                return false;
            }

            Log.Warning($"Raid of theme {theme.ID}, last attempt: {problem}; generated without it");
        }

        return true;
    }

    internal static string? GetSpecialRoomProblem(
        ProtoId<DungeonRoomPrototype> room,
        KsRaidDungeonRoomRecords? records,
        Dictionary<int, int> raidRoomOf)
    {
        if (records == null || records.Missing.Contains(room))
            return $"special room {room} was not placed";

        var placed = records.SpecialRooms.FindIndex(specialRoom => specialRoom.Prototype == room);
        if (placed < 0)
            return $"special room {room} was not placed";

        var roomIndex = records.SpecialRooms[placed].Room;
        if (records.Unreachable.Contains(roomIndex))
            return $"special room {room}'s door was joined to no corridor";

        return raidRoomOf.ContainsKey(roomIndex) ? null : $"special room {room} cannot be walked to";
    }
}
