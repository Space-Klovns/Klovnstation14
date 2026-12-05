using Content.Shared._KS14.Procedural;
using Content.Shared.Procedural;

namespace Content.Server.Procedural.DungeonJob;

// Same-folder partial of DungeonJob (CONTRIBUTING §3).
public sealed partial class DungeonJob
{
    /// <summary>
    ///     Where the corridor network may go around a dungeon's structural core (<see cref="Dungeon.KsCore"/>), if it
    ///         has one. Outside corridors keep a band clear around the core's edge, inside ones stay a band in from it,
    ///         so the two never share floor; a short lane straight out from each connector door crosses its band.
    ///         On a map with a belt (<see cref="Dungeon.KsSectors"/>) the same holds for every area: a corridor keeps to
    ///         its own, a band clear of every other, and lanes run straight out from gate doors too.
    /// </summary>
    private sealed class KsCorridorRegions
    {
        private readonly Dungeon _dungeon;
        private readonly KsDungeonCore? _core;
        private readonly KsDungeonSectors? _sectors;
        private readonly int _outerBand;
        private readonly int _coreBand;
        private readonly HashSet<Vector2i> _lanes = new();
        private readonly Dictionary<KsDungeonArea, Func<Vector2i, bool>> _areaForbidden = new();

        public readonly float OuterWidth;
        public readonly float CoreWidth;
        private readonly Func<Vector2i, bool> _outerForbidden;
        private readonly Func<Vector2i, bool> _coreForbidden;

        public KsCorridorRegions(Dungeon dungeon, KsCorridorNetworkDunGen gen)
        {
            _dungeon = dungeon;
            _core = dungeon.KsCore;
            _sectors = dungeon.KsSectors;
            OuterWidth = gen.WidthOf(KsDungeonRegion.Outer);
            CoreWidth = gen.WidthOf(KsDungeonRegion.Core);

            // A corridor's floor reaches ceil(width / 2) - 1 tiles past its path and its wall one more, so paths this
            // far from the edge leave walls a tile clear of it on each side.
            _outerBand = (int) Math.Ceiling(OuterWidth / 2f) + 1;
            _coreBand = (int) Math.Ceiling(CoreWidth / 2f) + 1;

            _outerForbidden = IsOuterForbidden;
            _coreForbidden = IsCoreForbidden;

            if (_core == null)
                return;

            foreach (var connector in _core.Connectors)
            {
                for (var k = 1; k < _outerBand; k++)
                {
                    _lanes.Add(connector.OuterDoor + connector.Outward.ToIntVec() * k);
                }

                if (KsSideOf(dungeon.Rooms[connector.Room], connector.InnerDoor) is not { } innerSide)
                    continue;

                for (var k = 1; k <= _coreBand; k++)
                {
                    _lanes.Add(connector.InnerDoor + innerSide.ToIntVec() * k);
                }
            }

            if (_sectors == null)
                return;

            foreach (var gate in _sectors.Gates)
            {
                var gateRoom = dungeon.Rooms[gate.Room];

                foreach (var door in new[] { gate.DoorA, gate.DoorB })
                {
                    if (KsSideOf(gateRoom, door) is not { } side)
                        continue;

                    for (var k = 1; k < _outerBand; k++)
                    {
                        _lanes.Add(door + side.ToIntVec() * k);
                    }
                }
            }
        }

        /// <summary>
        ///     Whether a room's doors are fixed: a core connector, a gate room, or a room whose prototype fixes its doors
        ///         (<see cref="DungeonRoomPrototype.KsDoors"/>). Its doors spur with no length cap, rooms near one no
        ///         corridor reaches get doors to run one from, and one still unreached is removed.
        /// </summary>
        public bool IsConnector(int roomIndex)
        {
            return (_core != null && _core.IsConnector(roomIndex)) ||
                   (_sectors != null && _sectors.IsGate(roomIndex)) ||
                   KsHasFixedDoors(_dungeon, roomIndex);
        }

        /// <summary>
        ///     The area a room's corridors run in: <see cref="Dungeon.KsAreaOf"/> on a map with a belt, else its region
        ///         with no sector.
        /// </summary>
        public KsDungeonArea AreaOfRoom(int roomIndex)
        {
            return _sectors != null ? _dungeon.KsAreaOf(roomIndex) : new KsDungeonArea(_dungeon.KsRegionOf(roomIndex), -1);
        }

        /// <summary>
        ///     The area a corridor from this door runs in: its room's, or for a connector's or gate's door the area it
        ///         opens onto.
        /// </summary>
        public KsDungeonArea AreaOfDoor(int roomIndex, Vector2i door)
        {
            var region = _dungeon.KsRegionOf(roomIndex);

            if (region == KsDungeonRegion.Gate && _sectors != null)
            {
                foreach (var gate in _sectors.Gates)
                {
                    if (gate.Room == roomIndex)
                        return door == gate.DoorA ? gate.AreaA : gate.AreaB;
                }
            }

            if (region != KsDungeonRegion.Connector || _core == null)
                return AreaOfRoom(roomIndex);

            foreach (var connector in _core.Connectors)
            {
                if (connector.Room == roomIndex && connector.OuterDoor == door)
                    return _sectors?.AreaAt(door) ?? new KsDungeonArea(KsDungeonRegion.Outer, -1);
            }

            return KsDungeonArea.Core;
        }

        /// <summary>
        ///     What a corridor of an area may not cross. Without a belt: the core's band for the core, the outer band
        ///         for everything else.
        /// </summary>
        public Func<Vector2i, bool> ForbiddenFor(KsDungeonArea area)
        {
            if (_sectors == null)
                return area.Region == KsDungeonRegion.Core ? _coreForbidden : _outerForbidden;

            if (!_areaForbidden.TryGetValue(area, out var forbidden))
            {
                forbidden = tile => IsAreaForbidden(area, tile);
                _areaForbidden[area] = forbidden;
            }

            return forbidden;
        }

        /// <summary>
        ///     Whether a new door of a room may open onto <paramref name="outside"/>: never on a connector or gate room
        ///         or a room with fixed doors, and otherwise only where its own area's corridors may go. The room's own
        ///         door rules are <see cref="KsDoorRuleAllows"/>'s.
        /// </summary>
        public bool DoorAllowed(int roomIndex, Vector2i outside)
        {
            var region = _dungeon.KsRegionOf(roomIndex);

            if (region is KsDungeonRegion.Connector or KsDungeonRegion.Gate || KsHasFixedDoors(_dungeon, roomIndex))
                return false;

            return !ForbiddenFor(AreaOfRoom(roomIndex))(outside);
        }

        private bool IsOuterForbidden(Vector2i tile)
        {
            return _core != null && _core.DepthOf(tile) >= -_outerBand && !_lanes.Contains(tile);
        }

        private bool IsCoreForbidden(Vector2i tile)
        {
            return _core != null && _core.DepthOf(tile) < _coreBand && !_lanes.Contains(tile);
        }

        /// <summary>
        ///     Outside its area, or a band or less from another one and not on a lane. The core's band is its own
        ///         width's, as without a belt; every other area's is the outer one.
        /// </summary>
        private bool IsAreaForbidden(KsDungeonArea area, Vector2i tile)
        {
            if (_sectors!.AreaAt(tile) != area)
                return true;

            if (_lanes.Contains(tile))
                return false;

            var band = area.Region == KsDungeonRegion.Core ? _coreBand : _outerBand;
            return _sectors.DistanceToOtherArea(tile) <= band;
        }
    }
}
