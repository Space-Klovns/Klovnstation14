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

            if (machine.On && GameTiming.CurTime >= machine.NextDrain)
            {
                machine.NextDrain += machine.DrainInterval;
                Drain((uid, machine));
            }
        }
    }

    /// <summary>
    ///     Takes one <see cref="KsSmokeMachineComponent.DrainInterval"/>'s use from the tank, switching off once it's dry.
    /// </summary>
    private void Drain(Entity<KsSmokeMachineComponent> entity)
    {
        if (!SolutionContainerSystem.TryGetSolution(entity.Owner, entity.Comp.Solution, out var tankEntity, out var tank))
            return;

        var use = UsePerSecond(entity.Comp) * (float) entity.Comp.DrainInterval.TotalSeconds;
        SolutionContainerSystem.SplitSolution(tankEntity.Value, use);
        if (tank.Volume <= 0)
            SetOn(entity, false);
    }

    /// <summary>
    ///     One puff: stops the machine if it can no longer run, waits while its last smoke still sits on its tile,
    ///         and otherwise spawns a cloud carrying a copy of the tank's mix. The tank is used by <see cref="Drain"/>.
    /// </summary>
    public bool TryPuff(Entity<KsSmokeMachineComponent> entity)
    {
        if (!CanRun(entity)
            || !SolutionContainerSystem.TryGetSolution(entity.Owner, entity.Comp.Solution, out _, out var tank))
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
        var carry = tank.Clone();
        if (carry.Volume > entity.Comp.CarryLimit)
            carry = carry.SplitSolution(entity.Comp.CarryLimit);

        var smoke = Spawn(entity.Comp.SmokePrototype, _mapSystem.GridTileToLocal(gridUid, grid, tile));
        if (!TryComp<SmokeComponent>(smoke, out var smokeComponent))
        {
            Log.Error($"Smoke prototype {entity.Comp.SmokePrototype} has no {nameof(SmokeComponent)}");
            Del(smoke);
            return false;
        }

        _smokeSystem.StartSmoke(smoke, carry, (float) entity.Comp.SmokeDuration.TotalSeconds, tiles, smokeComponent);
        return true;
    }
}
