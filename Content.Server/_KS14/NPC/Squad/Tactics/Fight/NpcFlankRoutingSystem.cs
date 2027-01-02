using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Server._KS14.NPC.Doors;
using Content.Server._KS14.NPC.Perception;
using Content.Server.NPC.Pathfinding;
using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.Squad.Tactics.Fight;

/// <summary>
///     Which ways round a flanker may take and which is best: the tiles a way keeps off, and what each way found costs.
///         For <see cref="NpcSquadFlankSystem"/>.
/// </summary>
public sealed partial class NpcFlankRoutingSystem : EntitySystem
{
    [Dependency] private NpcDoorSystem _npcDoorSystem = default!;
    [Dependency] private NpcLineOfSightSystem _npcLineOfSightSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    private const float FlankFrontWidth = 1.2f;

    /// <summary>
    ///     How near the flanker its own front is left open, for it to set off from at all.
    /// </summary>
    private const float FlankStartClearance = 1.6f;

    private const int FlankFinalStretch = 3;

    private const float FlankSightRange = 20f;

    private readonly List<MapCoordinates> _routePoints = new();

    /// <summary>
    ///     The tiles a way round keeps off, as walls, whichever fighter goes: those by the hostile, and the squad's own front,
    ///         between each fighter and the hostile. Worked out in the hostile's grid's own space, with the grid's inverse
    ///         matrix taken once, from the fighter positions of this update (<see cref="NpcSquadFightSnapshot.FighterCoordinates"/>).
    ///     <para>
    ///         Built once by <c>NpcSquadFlankSystem.StartFlankProbes</c> and never handed to a path job itself: the job adds this set to the
    ///             walls it searches round (<c>GetPathAvoiding</c>) on a worker thread, long after this update. Each probe gets a
    ///             copy of its own from <see cref="GetFlankAvoidedTiles"/>, so one probe's hole round its flanker, and the job
    ///             reading it, never touch another's or this one.
    ///     </para>
    /// </summary>
    public HashSet<(EntityUid Grid, Vector2i Tile)> GetFlankAvoidedBase(NpcSquadGroup group,
        MapCoordinates hostileCoordinates,
        out EntityUid gridUid,
        out Matrix3x2 inverse,
        out float tileSize)
    {
        var settings = group.Settings;
        var avoided = new HashSet<(EntityUid Grid, Vector2i Tile)>();
        inverse = Matrix3x2.Identity;
        tileSize = 1f;

        if (!_mapSystem.TryFindGridAt(hostileCoordinates, out gridUid, out var gridComponent))
            return avoided;

        tileSize = gridComponent.TileSize;
        inverse = _transformSystem.GetInvWorldMatrix(gridUid);

        var reach = settings.FlankHostileKeepOff;
        foreach (var fighterCoordinates in group.Fight.FighterCoordinates)
        {
            reach = MathF.Max(reach, (fighterCoordinates.Position - hostileCoordinates.Position).Length() + 1f);
        }

        var hostileTile = _mapSystem.TileIndicesFor(gridUid, gridComponent, hostileCoordinates);
        var tileReach = (int) MathF.Ceiling(reach);
        var hostileLocal = Vector2.Transform(hostileCoordinates.Position, inverse);

        // Round the hostile.
        var discReach = (int) MathF.Ceiling(settings.FlankHostileKeepOff / tileSize) + 1;
        for (var x = -discReach; x <= discReach; x++)
        {
            for (var y = -discReach; y <= discReach; y++)
            {
                var tile = hostileTile + new Vector2i(x, y);
                if ((GetTileCenter(tile, tileSize) - hostileLocal).Length() <= settings.FlankHostileKeepOff && IsInFlankSquare(tile, hostileTile, tileReach))
                    avoided.Add((gridUid, tile));
            }
        }

        // Along each fighter's line to it.
        foreach (var fighterCoordinates in group.Fight.FighterCoordinates)
        {
            var from = Vector2.Transform(fighterCoordinates.Position, inverse);
            var segment = hostileLocal - from;
            var segmentLengthSquared = MathF.Max(segment.LengthSquared(), 0.0001f);

            var margin = FlankFrontWidth + tileSize;
            var minTile = new Vector2i((int) MathF.Floor((MathF.Min(from.X, hostileLocal.X) - margin) / tileSize),
                (int) MathF.Floor((MathF.Min(from.Y, hostileLocal.Y) - margin) / tileSize));
            var maxTile = new Vector2i((int) MathF.Floor((MathF.Max(from.X, hostileLocal.X) + margin) / tileSize),
                (int) MathF.Floor((MathF.Max(from.Y, hostileLocal.Y) + margin) / tileSize));

            for (var x = Math.Max(minTile.X, hostileTile.X - tileReach); x <= Math.Min(maxTile.X, hostileTile.X + tileReach); x++)
            {
                for (var y = Math.Max(minTile.Y, hostileTile.Y - tileReach); y <= Math.Min(maxTile.Y, hostileTile.Y + tileReach); y++)
                {
                    var tile = new Vector2i(x, y);
                    var position = GetTileCenter(tile, tileSize);
                    var along = Math.Clamp(Vector2.Dot(position - from, segment) / segmentLengthSquared, 0f, 1f);

                    if ((from + segment * along - position).Length() <= FlankFrontWidth)
                        avoided.Add((gridUid, tile));
                }
            }
        }

        return avoided;
    }

    /// <summary>
    ///     <paramref name="baseAvoided"/> for one flanker: not the tiles by the flanker itself, which starts in the squad's
    ///         front. A copy that is the probe's own, as its path job reads (and adds to its walls from) it on a worker thread
    ///         after this update; <paramref name="baseAvoided"/> is not touched, and the next update's is a new one.
    /// </summary>
    public static HashSet<(EntityUid Grid, Vector2i Tile)> GetFlankAvoidedTiles(HashSet<(EntityUid Grid, Vector2i Tile)> baseAvoided,
        EntityUid gridUid,
        Matrix3x2 inverse,
        float tileSize,
        Vector2 flankerPosition)
    {
        var avoided = new HashSet<(EntityUid Grid, Vector2i Tile)>(baseAvoided);

        if (baseAvoided.Count == 0)
            return avoided;

        var flankerLocal = Vector2.Transform(flankerPosition, inverse);
        var flankerTile = new Vector2i((int) MathF.Floor(flankerLocal.X / tileSize), (int) MathF.Floor(flankerLocal.Y / tileSize));
        var reach = (int) MathF.Ceiling(FlankStartClearance / tileSize) + 1;

        for (var x = -reach; x <= reach; x++)
        {
            for (var y = -reach; y <= reach; y++)
            {
                var tile = flankerTile + new Vector2i(x, y);
                if ((GetTileCenter(tile, tileSize) - flankerLocal).Length() <= FlankStartClearance)
                    avoided.Remove((gridUid, tile));
            }
        }

        return avoided;
    }

    private static Vector2 GetTileCenter(Vector2i tile, float tileSize)
    {
        return new Vector2(tile.X + 0.5f, tile.Y + 0.5f) * tileSize;
    }

    private static bool IsInFlankSquare(Vector2i tile, Vector2i hostileTile, int tileReach)
    {
        return Math.Abs(tile.X - hostileTile.X) <= tileReach && Math.Abs(tile.Y - hostileTile.Y) <= tileReach;
    }

    /// <summary>
    ///     The best way round found and, if it is another flanker's and round the other side, the second best, each with its path.
    ///         Null where none was found.
    /// </summary>
    public void PickFlankRoutes(NpcSquadGroup group,
        NpcSquadFightComponent fightComponent,
        MapCoordinates hostileCoordinates,
        out NpcFlankProbe? first,
        out List<PathPoly>? firstPath,
        out NpcFlankProbe? second,
        out List<PathPoly>? secondPath)
    {
        first = null;
        second = null;
        firstPath = null;
        secondPath = null;
        var firstScore = float.MaxValue;
        var secondScore = float.MaxValue;

        foreach (var probe in fightComponent.FlankProbes)
        {
            // Nothing dearer than the second best is of any use.
            if (!TryScoreFlankRoute(group, probe, hostileCoordinates, secondScore, out var path, out var score))
                continue;

            if (score < firstScore)
            {
                if (first != null && IsOtherSide(first, probe))
                    (second, secondPath, secondScore) = (first, firstPath, firstScore);

                (first, firstPath, firstScore) = (probe, path, score);
            }
            else if (score < secondScore && first != null && IsOtherSide(first, probe))
            {
                (second, secondPath, secondScore) = (probe, path, score);
            }
        }
    }

    /// <summary>
    ///     Whether <paramref name="other"/> is a different flanker going round the other side from <paramref name="probe"/>.
    /// </summary>
    public static bool IsOtherSide(NpcFlankProbe probe, NpcFlankProbe other)
    {
        return probe.FlankerUid != other.FlankerUid && Math.Sign(probe.Turn.Theta) != Math.Sign(other.Turn.Theta);
    }

    /// <summary>
    ///     Whether a way found round is a flank at all, and what it costs: its length, and dearer the more of it the hostile
    ///         can see. Not one that is too long, or goes through a door the flanker cannot open; one past the hostile, or
    ///         through the squad's front, was never found (<see cref="GetFlankAvoidedBase"/>). Nor one whose length alone
    ///         is <paramref name="cutoff"/> or more, which no sight could make cheaper than what is already found.
    /// </summary>
    private bool TryScoreFlankRoute(NpcSquadGroup group,
        NpcFlankProbe probe,
        MapCoordinates hostileCoordinates,
        float cutoff,
        [NotNullWhen(true)] out List<PathPoly>? path,
        out float score)
    {
        path = null;
        score = float.MaxValue;
        var settings = group.Settings;

        var flankerIndex = group.Fight.Fighters.IndexOf(probe.FlankerUid);
        if (!probe.Path.IsCompletedSuccessfully || TerminatingOrDeleted(probe.FlankerUid) || flankerIndex < 0)
            return false;

#pragma warning disable RA0004 // checked above: it has finished, so this cannot wait on anything
        var result = probe.Path.Result;
#pragma warning restore RA0004

        if (result.Result != PathResult.Path || result.Path.Count == 0 || _npcDoorSystem.RunsThroughShutDoor(probe.FlankerUid, result.Path))
            return false;

        // How long it is first: most are turned away by that alone, before a single sight check.
        var length = 0f;
        var previous = group.Fight.FighterCoordinates[flankerIndex].Position;
        _routePoints.Clear();

        foreach (var poly in result.Path)
        {
            var point = _transformSystem.ToMapCoordinates(poly.Coordinates);
            length += (point.Position - previous).Length();
            previous = point.Position;
            _routePoints.Add(point);
        }

        if (length > settings.FlankMaxWalk || length >= cutoff)
            return false;

        var seen = 0;
        var looked = 0;

        // The last stretch has to be in sight of it, to shoot from: only the way there counts.
        var lookedUpTo = result.Path.Count - FlankFinalStretch;

        for (var i = 0; i < lookedUpTo; i++)
        {
            looked++;
            if (_npcLineOfSightSystem.InLineOfSight(hostileCoordinates, _routePoints[i], FlankSightRange))
                seen++;
        }

        var exposure = looked == 0 ? 0f : (float) seen / looked;
        path = result.Path;
        score = length * (1f + settings.FlankExposureCost * exposure);
        return true;
    }
}
