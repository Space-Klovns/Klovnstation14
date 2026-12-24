using System.Diagnostics.CodeAnalysis;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;

namespace Content.Server._KS14.Extraction.Generation;

public sealed partial class KsRaidLayoutSystem
{
    public const int SectorCount = 4;

    /// <summary>
    ///     Whether there are enough rooms to fill the distance zones. Ring zones go by sector, and a kind may be in no sector
    ///         at all.
    /// </summary>
    private static bool CheckZoneRoomCount(KsRaidLayoutBuild build, [NotNullWhen(false)] out string? failure)
    {
        var outerRoomCount = build.Rooms.FindAll(room => room.Role == KsRaidRoomRole.Outer).Count;
        if (!build.RingZones && outerRoomCount < build.OuterZoneCount)
        {
            failure = $"{outerRoomCount} rooms outside any core can be walked to, fewer than the {build.OuterZoneCount} zones they fill";
            return false;
        }

        failure = null;
        return true;
    }

    /// <summary>
    ///     Ring zones: each sector a kind, at random; the rest by ring. Nothing on a map without them.
    /// </summary>
    private static bool TryAssignRingZones(KsRaidLayoutBuild build, [NotNullWhen(false)] out string? failure)
    {
        failure = null;
        if (!build.RingZones)
            return true;

        // Drawn before the dungeon where the theme's special rooms hang on it: the same stream, the same draws.
        int[] zoneOfSector;
        if (build.SpecialRoomPlan?.ZoneOfSector is { } drawn)
            zoneOfSector = drawn;
        else if (!TryDrawSectorZones(build.Theme, build.Random, out zoneOfSector, out failure))
            return false;

        AssignRingZones(build.Rooms, build.Theme, zoneOfSector, build.RaidSectors);
        return true;
    }

    /// <summary>
    ///     Draws the kind of each sector from the theme's outer zones: first every zone's
    ///         <see cref="KsRaidZone.MinSectors"/>, each in a free sector at random, then the rest by
    ///         <see cref="KsRaidZone.SectorWeight"/> among the zones short of their <see cref="KsRaidZone.MaxSectors"/>.
    ///         <paramref name="zoneOfSector"/> is indexed by sector.
    /// </summary>
    internal static bool TryDrawSectorZones(
        KsRaidThemePrototype theme,
        System.Random random,
        out int[] zoneOfSector,
        [NotNullWhen(false)] out string? failure)
    {
        zoneOfSector = new int[SectorCount];
        Array.Fill(zoneOfSector, -1);
        var sectorsOfZone = new int[theme.Zones.Count];

        var freeSectors = new List<int>();
        for (var sector = 0; sector < SectorCount; sector++)
        {
            freeSectors.Add(sector);
        }

        for (var zone = 0; zone < theme.Zones.Count; zone++)
        {
            if (theme.Zones[zone].Ring != KsRaidRing.Outer)
                continue;

            for (var count = 0; count < theme.Zones[zone].MinSectors; count++)
            {
                if (freeSectors.Count == 0)
                {
                    failure = $"theme {theme.ID}'s outer zones ask for more than {SectorCount} sectors";
                    return false;
                }

                var pick = random.Next(freeSectors.Count);
                zoneOfSector[freeSectors[pick]] = zone;
                freeSectors.RemoveAt(pick);
                sectorsOfZone[zone]++;
            }
        }

        foreach (var sector in freeSectors)
        {
            var totalWeight = 0f;
            for (var zone = 0; zone < theme.Zones.Count; zone++)
            {
                if (CanTakeSector(theme.Zones[zone], sectorsOfZone[zone]))
                    totalWeight += theme.Zones[zone].SectorWeight;
            }

            if (totalWeight <= 0f)
            {
                failure = $"theme {theme.ID} has no outer zone left for sector {sector}";
                return false;
            }

            var roll = (float) random.NextDouble() * totalWeight;
            var chosen = -1;
            for (var zone = 0; zone < theme.Zones.Count; zone++)
            {
                if (!CanTakeSector(theme.Zones[zone], sectorsOfZone[zone]))
                    continue;

                chosen = zone;
                roll -= theme.Zones[zone].SectorWeight;
                if (roll < 0f)
                    break;
            }

            zoneOfSector[sector] = chosen;
            sectorsOfZone[chosen]++;
        }

        failure = null;
        return true;
    }

    private static bool CanTakeSector(KsRaidZone zone, int sectors)
    {
        return zone.Ring == KsRaidRing.Outer && zone.SectorWeight > 0f && sectors < zone.MaxSectors;
    }

    /// <summary>
    ///     Puts every room in its ring's zone, an outer-ring room in its sector's, and lists each sector's rooms in
    ///         <paramref name="raidSectors"/>.
    /// </summary>
    private static void AssignRingZones(List<KsRaidRoom> rooms, KsRaidThemePrototype theme, int[] zoneOfSector, List<KsRaidSector> raidSectors)
    {
        var beltZone = theme.Zones.FindIndex(zone => zone.Ring == KsRaidRing.Belt);
        var coreZone = theme.Zones.FindIndex(zone => zone.Ring == KsRaidRing.Core);

        foreach (var zone in zoneOfSector)
        {
            raidSectors.Add(new KsRaidSector { Zone = zone });
        }

        for (var index = 0; index < rooms.Count; index++)
        {
            var room = rooms[index];
            switch (room.Ring)
            {
                case KsRaidRing.Core:
                    room.Zone = coreZone;
                    break;
                case KsRaidRing.Belt:
                    room.Zone = beltZone;
                    break;
                default:
                    // Every outer-ring tile of a quartered map is in a sector.
                    room.Zone = zoneOfSector[room.Sector];
                    if (room.Role != KsRaidRoomRole.Gate)
                        raidSectors[room.Sector].Rooms.Add(index);
                    break;
            }
        }
    }

    /// <summary>
    ///     Zones by distance from the insertions, the core and what leads into it the deepest ones. Ring zones were assigned
    ///         by ring and sector already.
    /// </summary>
    private static void AssignDistanceZones(KsRaidLayoutBuild build)
    {
        if (build.RingZones)
            return;

        var theme = build.Theme;
        if (build.Core == null)
        {
            AssignZones(build.Rooms, theme);
            return;
        }

        AssignZones(build.Rooms.FindAll(room => room.Role == KsRaidRoomRole.Outer), theme, build.OuterZoneCount);

        foreach (var room in build.Rooms)
        {
            if (room.Role == KsRaidRoomRole.Core)
                room.Zone = Math.Max(theme.Zones.Count - 1, 0);
            else if (room.Role is KsRaidRoomRole.Connector or KsRaidRoomRole.Gate)
                room.Zone = Math.Max(theme.Zones.Count - 2, 0);
        }
    }

    /// <summary>
    ///     Puts each room in a zone by its <see cref="KsRaidRoom.Distance"/>, as a fraction of the farthest room's: the
    ///         first zone whose <see cref="KsRaidZone.MaxDistanceFraction"/> covers it, the last one otherwise. Then
    ///         no zone is left empty: where one would be, the boundary next to it moves by as few rooms as it takes,
    ///         keeping every nearer room in a zone no deeper than every farther one. Needs at least as many rooms as
    ///         zones.
    /// </summary>
    public static void AssignZones(List<KsRaidRoom> rooms, KsRaidThemePrototype theme)
    {
        AssignZones(rooms, theme, theme.Zones.Count);
    }

    /// <summary>
    ///     <see cref="AssignZones(List{KsRaidRoom}, KsRaidThemePrototype)"/> over the theme's first
    ///         <paramref name="zoneCount"/> zones only, the last of them catching the rest.
    /// </summary>
    public static void AssignZones(List<KsRaidRoom> rooms, KsRaidThemePrototype theme, int zoneCount)
    {
        zoneCount = Math.Min(zoneCount, theme.Zones.Count);
        if (zoneCount == 0 || rooms.Count < zoneCount)
        {
            foreach (var room in rooms)
            {
                room.Zone = zoneCount == 0 ? 0 : GetZone(theme, room.Distance, MaxRoomDistance(rooms), zoneCount);
            }

            return;
        }

        // Nearest first; rooms as far as each other keep the layout's order, so one seed gives one result.
        var order = new List<int>(rooms.Count);
        for (var index = 0; index < rooms.Count; index++)
        {
            order.Add(index);
        }

        order.Sort((first, second) =>
        {
            var byDistance = rooms[first].Distance.CompareTo(rooms[second].Distance);
            return byDistance != 0 ? byDistance : first.CompareTo(second);
        });

        // firstOfZone[zone]: position in that order of the zone's first room. Zones by distance never decrease
        // along it, so counting the rooms of nearer zones gives it.
        var farthest = MaxRoomDistance(rooms);
        var firstOfZone = new int[zoneCount + 1];
        foreach (var index in order)
        {
            var zone = GetZone(theme, rooms[index].Distance, farthest, zoneCount);
            for (var deeper = zone + 1; deeper <= zoneCount; deeper++)
            {
                firstOfZone[deeper]++;
            }
        }

        // Each zone starts at least one room after the one before it and leaves at least one room for each zone
        // after it.
        firstOfZone[0] = 0;
        firstOfZone[zoneCount] = rooms.Count;
        for (var zone = 1; zone < zoneCount; zone++)
        {
            firstOfZone[zone] = Math.Clamp(firstOfZone[zone], firstOfZone[zone - 1] + 1, rooms.Count - (zoneCount - zone));
        }

        for (var zone = 0; zone < zoneCount; zone++)
        {
            for (var position = firstOfZone[zone]; position < firstOfZone[zone + 1]; position++)
            {
                rooms[order[position]].Zone = zone;
            }
        }
    }

    /// <summary>
    ///     The first zone whose <see cref="KsRaidZone.MaxDistanceFraction"/> of <paramref name="farthest"/> covers the
    ///         distance; the last one otherwise.
    /// </summary>
    public static int GetZone(KsRaidThemePrototype theme, int distance, int farthest)
    {
        return GetZone(theme, distance, farthest, theme.Zones.Count);
    }

    private static int GetZone(KsRaidThemePrototype theme, int distance, int farthest, int zoneCount)
    {
        for (var zone = 0; zone < zoneCount; zone++)
        {
            if (distance <= theme.Zones[zone].MaxDistanceFraction * farthest)
                return zone;
        }

        return Math.Max(0, zoneCount - 1);
    }

    private static int MaxRoomDistance(List<KsRaidRoom> rooms)
    {
        var farthest = 0;
        foreach (var room in rooms)
        {
            farthest = Math.Max(farthest, room.Distance);
        }

        return farthest;
    }
}
