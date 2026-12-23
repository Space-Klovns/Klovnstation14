using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Atmos.Monitor.Components;
using Content.Server.Atmos.Monitor.Systems;
using Content.Server.Power.EntitySystems;
using Content.Server.Shuttles.Components;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.Monitor;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Power;
using Robust.Server.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Map.Enumerators; // KS14

namespace Content.Server.Doors.Systems
{
    public sealed partial class FirelockSystem : SharedFirelockSystem
    {
        [Dependency] private SharedDoorSystem _doorSystem = default!;
        [Dependency] private AtmosphereSystem _atmosSystem = default!;
        [Dependency] private SharedAppearanceSystem _appearance = default!;
        [Dependency] private SharedMapSystem _mapping = default!;
        [Dependency] private PointLightSystem _pointLight = default!;

        [Dependency] private EntityQuery<AtmosAlarmableComponent> _atmosAlarmQuery = default!;
        [Dependency] private EntityQuery<AirtightComponent> _airtightQuery = default!;
        [Dependency] private EntityQuery<AppearanceComponent> _appearanceQuery = default!;
        [Dependency] private EntityQuery<PointLightComponent> _pointLightQuery = default!;

        private const int UpdateInterval = 8; // KS14: 30 -> 8, and only an eighth of the firelocks each tick
        private int _accumulatedTicks;

        // KS14 start
        [Dependency] private EntityQuery<DoorComponent> _doorQuery = default!;
        private readonly List<Vector2i> _tiles = new(5);
        private readonly List<AtmosDirection> _directions = new(4);
        // KS14 end

        public override void Initialize()
        {
            base.Initialize();

            SubscribeLocalEvent<FirelockComponent, AtmosAlarmEvent>(OnAtmosAlarm);
            SubscribeLocalEvent<FirelockComponent, PowerChangedEvent>(PowerChanged);
        }

        private void PowerChanged(EntityUid uid, FirelockComponent component, ref PowerChangedEvent args)
        {
            component.Powered = args.Powered;
            Dirty(uid, component);
        }

        public override void Update(float frameTime)
        {
            _accumulatedTicks = (_accumulatedTicks + 1) % UpdateInterval; // KS14: the phase of this tick

            // KS14 start: each firelock has its own tick in the interval, so their checks don't all land on one
            var query = EntityQueryEnumerator<FirelockComponent>();
            while (query.MoveNext(out var uid, out var firelock))
            {
                if (uid.Id % UpdateInterval != _accumulatedTicks || !_doorQuery.TryComp(uid, out var door))
                    continue;
                // KS14 end

                if (_atmosAlarmQuery.TryComp(uid, out var alarmable)
                    && alarmable.LastAlarmState == AtmosAlarmType.Danger
                    && this.IsPowered(uid, EntityManager)
                    && door.State == DoorState.Open)
                {
                    EmergencyPressureStop(uid, firelock, door);
                }

                // only bother to check pressure on doors that are some variation of closed.
                if (door.State != DoorState.Closed
                    && door.State != DoorState.Welded
                    && door.State != DoorState.Denying)
                {
                    continue;
                }

                if (_airtightQuery.TryGetComponent(uid, out var airtight)
                    && _appearanceQuery.TryGetComponent(uid, out var appearance))
                {
                    var (pressure, fire) = CheckPressureAndFire(uid, firelock, airtight);
                    // KS14: Removed ClosedLights appearance data here
                    var changed = firelock.Temperature != fire || firelock.Pressure != pressure; // KS14: only network changes
                    firelock.Temperature = fire;
                    firelock.Pressure = pressure;
                    _appearance.SetData(uid, FirelockVisuals.PressureWarning, pressure, appearance);
                    _appearance.SetData(uid, FirelockVisuals.TemperatureWarning, fire, appearance);
                    if (changed) // KS14
                        Dirty(uid, firelock);

                    if (_pointLightQuery.TryComp(uid, out var pointLight))
                    {
                        _pointLight.SetEnabled(uid, fire | pressure, pointLight);
                    }
                }
            }
        }

        private void OnAtmosAlarm(EntityUid uid, FirelockComponent component, AtmosAlarmEvent args)
        {
            if (!this.IsPowered(uid, EntityManager))
                return;

            if (!TryComp<DoorComponent>(uid, out var doorComponent))
                return;

            if (args.AlarmType == AtmosAlarmType.Normal)
            {
                _appearance.SetData(uid, DoorVisuals.ClosedLights, false); // KS14
                if (doorComponent.State == DoorState.Closed)
                {
                    _doorSystem.TryOpen(uid);
                }
            }
            else if (args.AlarmType == AtmosAlarmType.Danger)
            {
                _appearance.SetData(uid, DoorVisuals.ClosedLights, true); // KS14
                EmergencyPressureStop(uid, component, doorComponent);
            }
        }

        public (bool Pressure, bool Fire) CheckPressureAndFire(EntityUid uid, FirelockComponent firelock)
        {
            if (_airtightQuery.TryGetComponent(uid, out AirtightComponent? airtight))
                return CheckPressureAndFire(uid, firelock, airtight);
            return (false, false);
        }

        public (bool Pressure, bool Fire) CheckPressureAndFire(
        EntityUid uid,
        FirelockComponent firelock,
        AirtightComponent airtight)
        {
            if (!airtight.AirBlocked)
                return (false, false);

            if (TryComp(uid, out DockingComponent? dock) && dock.Docked)
            {
                // Currently docking automatically opens the doors. But maybe in future, check the pressure difference before opening doors?
                return (false, false);
            }

            var xform = Transform(uid);
            if (!HasComp<GridAtmosphereComponent>(xform.ParentUid))
                return (false, false);

            var grid = Comp<MapGridComponent>(xform.ParentUid);
            var pos = _mapping.CoordinatesToTile(xform.ParentUid, grid, xform.Coordinates);
            var minPressure = float.MaxValue;
            var maxPressure = float.MinValue;
            var minTemperature = float.MaxValue;
            var maxTemperature = float.MinValue;
            var holdingFire = false;
            var holdingPressure = false;

            // We cannot simply use `_atmosSystem.GetAdjacentTileMixtures` because of how the `includeBlocked` option
            // works, we want to ignore the firelock's blocking, while including blockers on other tiles.
            // GetAdjacentTileMixtures also ignores empty/non-existent tiles, which we don't want. Additionally, for
            // edge-fire locks, we only want to enumerate over a single directions. So AFAIK there is no nice way of
            // achieving all this using existing atmos functions, and the functionality is too specialized to bother
            // adding new public atmos system functions.

            // KS14 start: reused lists
            var tiles = _tiles;
            var directions = _directions;
            tiles.Clear();
            directions.Clear();
            // KS14 end
            for (var i = 0; i < Atmospherics.Directions; i++)
            {
                var dir = (AtmosDirection)(1 << i);
                if (airtight.AirBlockedDirection.HasFlag(dir))
                {
                    directions.Add(dir);
                    tiles.Add(pos.Offset(dir));
                }
            }

            // May also have to consider pressure on the same tile as the firelock.
            var count = tiles.Count;
            if (airtight.AirBlockedDirection != AtmosDirection.All)
                tiles.Add(pos);

            var gasses = _atmosSystem.GetTileMixtures(xform.ParentUid, xform.MapUid, tiles);
            if (gasses == null)
                return (false, false);

            for (var i = 0; i < count; i++)
            {
                var gas = gasses[i];
                var dir = directions[i];
                var adjacentPos = tiles[i];

                if (gas != null)
                {
                    // Is there some airtight entity blocking this direction? If yes, don't include this direction in the
                    // pressure differential
                    if (HasAirtightBlocker(_mapping.GetAnchoredEntities(xform.ParentUid, grid, adjacentPos), dir.GetOpposite()))
                        continue;

                    var p = gas.Pressure;
                    minPressure = Math.Min(minPressure, p);
                    maxPressure = Math.Max(maxPressure, p);
                    minTemperature = Math.Min(minTemperature, gas.Temperature);
                    maxTemperature = Math.Max(maxTemperature, gas.Temperature);
                }

                holdingPressure |= maxPressure - minPressure > firelock.PressureThreshold;
                holdingFire |= maxTemperature - minTemperature > firelock.TemperatureThreshold;

                if (holdingPressure && holdingFire)
                    return (holdingPressure, holdingFire);
            }

            if (airtight.AirBlockedDirection == AtmosDirection.All)
                return (holdingPressure, holdingFire);

            var local = gasses[count];
            if (local != null)
            {
                var p = local.Pressure;
                minPressure = Math.Min(minPressure, p);
                maxPressure = Math.Max(maxPressure, p);
                minTemperature = Math.Min(minTemperature, local.Temperature);
                maxTemperature = Math.Max(maxTemperature, local.Temperature);
            }
            else
            {
                minPressure = Math.Min(minPressure, 0);
                maxPressure = Math.Max(maxPressure, 0);
                minTemperature = Math.Min(minTemperature, 0);
                maxTemperature = Math.Max(maxTemperature, 0);
            }

            holdingPressure |= maxPressure - minPressure > firelock.PressureThreshold;
            holdingFire |= maxTemperature - minTemperature > firelock.TemperatureThreshold;

            return (holdingPressure, holdingFire);
        }

        private bool HasAirtightBlocker(AnchoredEntitiesEnumerator /* KS14: was IEnumerable<EntityUid>, which boxed it */ enumerable, AtmosDirection dir)
        {
            foreach (var ent in enumerable)
            {
                if (!_airtightQuery.TryGetComponent(ent, out var airtight) || !airtight.AirBlocked)
                    continue;

                if ((airtight.AirBlockedDirection & dir) == dir)
                    return true;
            }

            return false;
        }
    }
}
