using Content.Server._KS14.Flood.Hive;
using Content.Shared._KS14.Examine;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Tiles;
using Content.Shared.Doors.Components;
using Content.Shared.Examine;
using Content.Shared.Whitelist;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Biomass;

/// <summary>
/// Has carpet slowly turn the doors beside it into the Flood's own. Clearing the carpet away undoes the work.
/// </summary>
public sealed partial class KsFloodDoorDigestionSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private EntityWhitelistSystem _whitelistSystem = default!;
    [Dependency] private KsFloodBuildingSystem _buildingSystem = default!;
    [Dependency] private KsFloodCarpetSystem _carpetSystem = default!;
    [Dependency] private KsFloodHiveSystem _hiveSystem = default!;
    [Dependency] private KsFloodReplacementSystem _replacementSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private EntityQuery<KsFloodCarpetGridComponent> _carpetGridQuery = default!;
    [Dependency] private EntityQuery<KsFloodDigestedDoorComponent> _digestedQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    // Digesting adds and removes components and replaces doors, so it waits until they are no longer being enumerated.
    private readonly List<EntityUid> _doors = new();

    private TimeSpan _nextPass;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_gameTiming.CurTime < _nextPass)
            return;

        var digestion = _hiveSystem.GetState().DoorDigestion;
        _nextPass = _gameTiming.CurTime + digestion.Interval;

        DigestDoors(digestion);
    }

    /// <summary>
    /// Looks at the doors on the next tick rather than at the end of the interval.
    /// </summary>
    public void RequestPass()
        => _nextPass = TimeSpan.Zero;

    private void DigestDoors(KsFloodDoorDigestion digestion)
    {
        // Whatever became of the hive or the grid's carpet, a door that was being digested can recover.
        _doors.Clear();
        var digestedQuery = EntityQueryEnumerator<KsFloodDigestedDoorComponent>();
        while (digestedQuery.MoveNext(out var uid, out _))
        {
            _doors.Add(uid);
        }

        // Tissue without a hive to feed it only lingers.
        var alive = _hiveSystem.HasLivingForms();
        if (alive)
        {
            var query = EntityQueryEnumerator<DoorComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out _, out var transformComponent))
            {
                if (!_digestedQuery.HasComp(uid) && transformComponent.Anchored && _carpetGridQuery.HasComp(transformComponent.GridUid))
                    _doors.Add(uid);
            }
        }

        var progress = digestion.Interval * _hiveSystem.GetConversionSpeed();
        foreach (var doorUid in _doors)
        {
            if (!_whitelistSystem.CheckBoth(doorUid, digestion.Blacklist, digestion.Whitelist) || !HasCarpetBeside(doorUid))
            {
                RemComp<KsFloodDigestedDoorComponent>(doorUid);
                continue;
            }

            if (!alive)
                continue;

            var digestedComponent = EnsureComp<KsFloodDigestedDoorComponent>(doorUid);
            digestedComponent.Progress += progress;
            if (digestedComponent.Progress >= digestion.Duration)
                _replacementSystem.TryReplace(doorUid, digestion.Replacement);
        }
    }

    private bool HasCarpetBeside(EntityUid doorUid)
    {
        var transformComponent = Transform(doorUid);
        if (!transformComponent.Anchored || transformComponent.GridUid is not { } gridUid ||
            !_gridQuery.TryComp(gridUid, out var gridComponent))
            return false;

        Entity<MapGridComponent> grid = (gridUid, gridComponent);
        var tile = _mapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates);
        foreach (var offset in KsFloodTileSystem.Neighbours)
        {
            if (_carpetSystem.HasCarpet(grid, tile + offset) && !_buildingSystem.HasBarrierBetween(grid, tile, tile + offset))
                return true;
        }

        return false;
    }

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsFloodDigestedDoorComponent> entity, ref ExaminedEvent args)
    {
        using (args.PushKsGroup(nameof(KsFloodDigestedDoorComponent), KsExaminePriority.State))
        {
            args.PushMarkup(Loc.GetString("ks-flood-examine-door-digested"));
        }
    }
}
