using Content.Server.Fluids.EntitySystems;
using Content.Shared._KS14.Chemistry.SmokeMachine;
using Content.Shared.Chemistry.Components;
using Content.Shared.FixedPoint;
using Robust.Server.GameObjects;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Chemistry.SmokeMachine;

/// <inheritdoc/>
public sealed partial class KsSmokeMachineSystem : KsSharedSmokeMachineSystem
{
    [Dependency] private MapSystem _mapSystem = default!;
    [Dependency] private SmokeSystem _smokeSystem = default!;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<KsSmokeMachineComponent>();
        while (query.MoveNext(out var uid, out var machine))
        {
            if (!machine.On)
                continue;

            if (GameTiming.CurTime >= machine.NextPuff)
            {
                machine.NextPuff += machine.PuffInterval;
                TryPuff((uid, machine));
            }
        }
    }

    /// <summary>
    ///     One puff: stops the machine if it can no longer run, waits while smoke (its own or anyone's) still sits on its
    ///         tile, and otherwise spawns a cloud carrying reagents moved out of the tank, switching off once the tank is
    ///         dry. A puff that waits takes nothing.
    /// </summary>
    public bool TryPuff(Entity<KsSmokeMachineComponent> entity)
    {
        if (!CanRun(entity)
            || !SolutionContainerSystem.TryGetSolution(entity.Owner, entity.Comp.Solution, out var tankEntity, out var tank))
        {
            SetOn(entity, false);
            return false;
        }

        var xform = Transform(entity);
        if (xform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return false;

        var tile = _mapSystem.TileIndicesFor(gridUid, grid, xform.Coordinates);
        var anchored = _mapSystem.GetAnchoredEntitiesEnumerator(gridUid, grid, tile);
        while (anchored.MoveNext(out var anchoredUid))
        {
            if (HasComp<SmokeComponent>(anchoredUid))
                return false;
        }

        var tiles = PuffTiles(entity.Comp);
        var carry = SolutionContainerSystem.SplitSolution(tankEntity.Value, entity.Comp.CarryLimit);
        var smoke = Spawn(entity.Comp.SmokePrototype, _mapSystem.GridTileToLocal(gridUid, grid, tile));
        _smokeSystem.StartSmoke(smoke, carry, (float) entity.Comp.SmokeDuration.TotalSeconds, tiles, Comp<SmokeComponent>(smoke));

        if (tank.Volume <= 0)
            SetOn(entity, false);

        return true;
    }
}
