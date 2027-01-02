using Content.Server.Atmos.EntitySystems;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Reaction;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs.Components;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Fluidmos.Vapor;

/// <summary>
///     Has the vapor of reagents marked for it (<see cref="KsFluidmosReagentData.VaporTouchRate"/>) act on the skin of
///         whoever stands in it. What acts is gone from the air.
/// </summary>
public sealed partial class KsVaporTouchSystem : EntitySystem
{
    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private KsFluidmosPropertiesSystem _propertiesSystem = default!;
    [Dependency] private ReactiveSystem _reactiveSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityQuery<GridAtmosphereComponent> _gridAtmosphereQuery = default!;

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    private TimeSpan _nextTouch;

    /// <summary>
    ///     Who stands in vapor this time. Gathered first, as a touch may kill, and that may delete.
    /// </summary>
    private readonly List<(EntityUid Uid, GasMixture Air)> _exposed = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_gameTiming.CurTime < _nextTouch)
            return;

        _nextTouch = _gameTiming.CurTime + Interval;

        var query = EntityQueryEnumerator<MobStateComponent, ReactiveComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out _, out var transformComponent))
        {
            if (!StandsInDryAir((uid, transformComponent)) && _atmosphereSystem.GetContainingMixture(uid) is { Immutable: false, Fluid.VaporMoles: > 0f } air)
                _exposed.Add((uid, air));
        }

        foreach (var (uid, air) in _exposed)
        {
            if (!TerminatingOrDeleted(uid))
                Touch(uid, air, (float)Interval.TotalSeconds);
        }

        _exposed.Clear();
    }

    /// <summary>
    ///     A cheap no for nearly everyone. Only for those right on a grid, as whatever else holds somebody (a locker, a mech) may
    ///         have air of its own.
    /// </summary>
    private bool StandsInDryAir(Entity<TransformComponent> entity)
    {
        return entity.Comp.GridUid is { } gridUid
            && entity.Comp.ParentUid == gridUid
            && _gridAtmosphereQuery.TryComp(gridUid, out var gridAtmosphereComponent)
            && _atmosphereSystem.KsGetTile(gridAtmosphereComponent, _transformSystem.GetGridTilePositionOrDefault((entity.Owner, entity.Comp)))?.Air?.Fluid == null;
    }

    /// <summary>
    ///     Has <paramref name="seconds"/> worth of the vapor in <paramref name="air"/> act on somebody's skin.
    /// </summary>
    public void Touch(EntityUid uid, GasMixture air, float seconds)
    {
        if (air.Fluid is not { } fluid)
            return;

        var touched = false;
        // Backwards, as using one up moves the last into its place.
        for (var i = fluid.Count - 1; i >= 0; i--)
        {
            var key = fluid.Reagents.GetKey(i);
            if (!_propertiesSystem.TryGetProperties(key.Prototype, out var properties) || properties.VaporTouchRate <= 0f)
                continue;

            var amount = fluid.Reagents.GetAmount(i);
            var share = MathF.Min(properties.VaporTouchRate * seconds, 1f);
            var units = FixedPoint2.New(amount.Vapor * share / properties.MolesPerUnit);
            if (units <= FixedPoint2.Zero)
                continue;

            // A settled tile has to share again now that it holds less. Before the touch, which may delete somebody.
            if (!touched)
                _atmosphereSystem.GetContainingMixture(uid, excite: true);

            touched = true;
            amount.Vapor = KsFluidAmount.Remainder(amount.Vapor, (float)units * properties.MolesPerUnit);
            fluid.SetAmount(key, amount);
            _reactiveSystem.ReactionEntity(uid, ReactionMethod.Touch, new ReagentQuantity(key.ToReagentId(), units));
        }

        if (fluid.IsEmpty)
            air.Fluid = null;
    }
}
