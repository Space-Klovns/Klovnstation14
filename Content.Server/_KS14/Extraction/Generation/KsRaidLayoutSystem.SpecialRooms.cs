using System.Diagnostics.CodeAnalysis;
using Content.Server._KS14.Extraction.Generation.Exits;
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

    /// <summary>
    ///     The raid's exits, one prototype per extraction tile, those whose kind is a room first
    ///         (<see cref="Exits.KsRaidExitMixer.RoomKindsFirst"/>); drawn before the dungeon because the rooms are
    ///         asked of it. Empty if the rule names no extraction point.
    /// </summary>
    public List<EntProtoId> ExitPrototypes = new();

    /// <summary>
    ///     The special room each room-kind exit asked for, in <see cref="ExitPrototypes"/> order.
    /// </summary>
    public readonly List<KsExitRoomSlot> ExitRooms = new();
}

/// <param name="Room">The room the exit asked for.</param>
/// <param name="Occurrence">Which of the requests for <paramref name="Room"/> this is, from 0.</param>
public readonly record struct KsExitRoomSlot(ProtoId<DungeonRoomPrototype> Room, int Occurrence);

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
        List<EntProtoId> exitPrototypes,
        [NotNullWhen(true)] out KsRaidSpecialRoomPlan? plan,
        [NotNullWhen(false)] out string? failure)
    {
        plan = new KsRaidSpecialRoomPlan { GoOnWithout = lastAttempt, ExitPrototypes = exitPrototypes };
        failure = null;
        var exitRoomKinds = exitPrototypes.FindAll(prototype => KsRaidExitMixer.GetRoom(theme.Exits, prototype) != null);
        if (theme.SpecialRooms.Count == 0 && theme.Power?.Grid?.PowerRoom == null && exitRoomKinds.Count == 0)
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

            plan.Requests.Add(new KsSpecialRoomRequest { Room = specialRoom.Room, Region = GetRegion(specialRoom, ringZones) });
        }

        if (ringZones && theme.Power?.Grid?.PowerRoom is { } powerRoom)
            AddPowerRoomRequests(plan, theme, powerRoom);

        AddExitRoomRequests(plan, theme, exitRoomKinds, ringZones);
        return true;
    }

    private static KsSpecialRoomRegion GetRegion(KsRaidSpecialRoom specialRoom, bool ringZones)
    {
        return !ringZones
            ? KsSpecialRoomRegion.Any
            : specialRoom.Ring == KsRaidRing.Belt ? KsSpecialRoomRegion.Belt : KsSpecialRoomRegion.Outer;
    }

    /// <summary>
    ///     A room for each exit whose kind is one, after every other request: asked in the exits' order, each of the
    ///         same room after the one before.
    /// </summary>
    private static void AddExitRoomRequests(KsRaidSpecialRoomPlan plan, KsRaidThemePrototype theme, List<EntProtoId> exitRoomKinds, bool ringZones)
    {
        foreach (var prototype in exitRoomKinds)
        {
            var specialRoom = KsRaidExitMixer.GetRoom(theme.Exits, prototype)!;
            var occurrence = plan.Requests.FindAll(request => request.Room == specialRoom.Room).Count;
            plan.Requests.Add(new KsSpecialRoomRequest { Room = specialRoom.Room, Region = GetRegion(specialRoom, ringZones) });
            plan.ExitRooms.Add(new KsExitRoomSlot(specialRoom.Room, occurrence));
        }
    }

    /// <summary>
    ///     A power room for each district but the core's that has a strip: one in the belt, and one in each quarter of
    ///         the outer ring, which the dungeon's turning of the preset makes one in each sector. A district whose
    ///         zone has no <see cref="KsRaidZone.Substation"/> has no strip, so no room.
    /// </summary>
    private static void AddPowerRoomRequests(KsRaidSpecialRoomPlan plan, KsRaidThemePrototype theme, ProtoId<DungeonRoomPrototype> powerRoom)
    {
        if (theme.Zones.Exists(zone => zone.Ring == KsRaidRing.Belt && zone.Substation))
            plan.Requests.Add(new KsSpecialRoomRequest { Room = powerRoom, Region = KsSpecialRoomRegion.Belt });

        for (var quarter = 0; quarter < SectorCount; quarter++)
        {
            var zone = plan.ZoneOfSector is { } zoneOfSector && quarter < zoneOfSector.Length ? zoneOfSector[quarter] : -1;
            if (zone >= 0 && !theme.Zones[zone].Substation)
                continue;

            plan.Requests.Add(new KsSpecialRoomRequest { Room = powerRoom, Region = KsSpecialRoomRegion.Outer, Quarter = quarter });
        }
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
    ///     What every dungeon recorded of its rooms, their indices shifted as in <see cref="KsDungeonCore.Flatten"/>.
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

        var asked = new Dictionary<ProtoId<DungeonRoomPrototype>, int>();
        foreach (var request in plan.Requests)
        {
            var occurrence = asked.GetValueOrDefault(request.Room);
            asked[request.Room] = occurrence + 1;
            if (GetSpecialRoomProblem(request.Room, records, raidRoomOf, occurrence) is not { } problem)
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

    /// <param name="occurrence">Which of the requests for <paramref name="room"/> this is, from 0.</param>
    internal static string? GetSpecialRoomProblem(
        ProtoId<DungeonRoomPrototype> room,
        KsRaidDungeonRoomRecords? records,
        Dictionary<int, int> raidRoomOf,
        int occurrence = 0)
    {
        if (records == null)
            return $"special room {room} was not placed";

        if (FindPlacedRoom(room, records, occurrence) is not { } roomIndex)
            return $"special room {room} was not placed";

        if (records.Unreachable.Contains(roomIndex))
            return $"special room {room}'s door was joined to no corridor";

        return raidRoomOf.ContainsKey(roomIndex) ? null : $"special room {room} cannot be walked to";
    }

    /// <summary>
    ///     The dungeon room index of the <paramref name="occurrence"/>th placed special room of this prototype, from 0:
    ///         the room asked for a second time is the second one placed, and so on. Null if there are not so many.
    /// </summary>
    internal static int? FindPlacedRoom(ProtoId<DungeonRoomPrototype> room, KsRaidDungeonRoomRecords records, int occurrence)
    {
        var placedRooms = records.SpecialRooms.FindAll(specialRoom => specialRoom.Prototype == room);
        return occurrence < placedRooms.Count ? placedRooms[occurrence].Room : null;
    }
}
