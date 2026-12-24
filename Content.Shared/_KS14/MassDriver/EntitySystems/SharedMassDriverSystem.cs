using Content.Shared._KS14.MassDriver.Components;
using Content.Shared.Throwing;
using Content.Shared.Power;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Audio;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.MassDriver.EntitySystems;

public abstract partial class SharedMassDriverSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ThrowingSystem _throwing = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedAmbientSoundSystem _audioSystem = default!;

    private readonly HashSet<EntityUid> _targets = new();

    // Cached: a lambda written at the call site captures this and allocates a delegate for every active driver.
    private Predicate<EntityUid> _isAnchored = default!;

    public override void Initialize()
    {
        base.Initialize();

        _isAnchored = target => Transform(target).Anchored;
    }

    /// <summary>
    /// Sets whether the driver is hacked, and sends it to clients: nothing else syncs it.
    /// </summary>
    public void SetHacked(Entity<MassDriverComponent> entity, bool hacked)
    {
        if (entity.Comp.Hacked == hacked)
            return;

        entity.Comp.Hacked = hacked;
        Dirty(entity);
    }

    #region Console

    [SubscribeLocalEvent]
    private void OnModeChosen(Entity<MassDriverConsoleComponent> console, ref MassDriverModeMessage args)
    {
        foreach (var driverUid in console.Comp.MassDrivers)
        {
            if (!TryComp<MassDriverComponent>(driverUid, out var driverComponent))
                continue;

            driverComponent.Mode = args.Mode;
            Dirty(driverUid, driverComponent);
            OnDriverModeChanged((driverUid, driverComponent));
        }

        UpdateUi(console);
    }

    [SubscribeLocalEvent]
    private void OnThrowSpeedChosen(Entity<MassDriverConsoleComponent> console, ref MassDriverThrowSpeedMessage args)
    {
        foreach (var driverUid in console.Comp.MassDrivers)
        {
            if (!TryComp<MassDriverComponent>(driverUid, out var driverComponent))
                continue;

            driverComponent.CurrentThrowSpeed = Math.Clamp(args.Speed, driverComponent.MinThrowSpeed, driverComponent.MaxThrowSpeed);
            Dirty(driverUid, driverComponent);
        }

        UpdateUi(console);
    }

    [SubscribeLocalEvent]
    private void OnThrowDistanceChosen(Entity<MassDriverConsoleComponent> console, ref MassDriverThrowDistanceMessage args)
    {
        foreach (var driverUid in console.Comp.MassDrivers)
        {
            if (!TryComp<MassDriverComponent>(driverUid, out var driverComponent))
                continue;

            driverComponent.CurrentThrowDistance = Math.Clamp(args.Distance, driverComponent.MinThrowDistance, driverComponent.MaxThrowDistance);
            Dirty(driverUid, driverComponent);
        }

        UpdateUi(console);
    }

    /// <summary>
    ///     Starts or stops a driver whose mode was just chosen. Only the server runs drivers.
    /// </summary>
    protected virtual void OnDriverModeChanged(Entity<MassDriverComponent> driver)
    {
    }

    /// <summary>
    ///     Refreshes the console's window, if it is open here.
    /// </summary>
    protected virtual void UpdateUi(Entity<MassDriverConsoleComponent> console)
    {
    }

    #endregion

    #region Logic

    /// <summary>
    ///     Losing power stops the driver in either mode. Getting it back starts only an automatic one.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnPowerChanged(Entity<MassDriverComponent> entity, ref PowerChangedEvent args)
    {
        if (!args.Powered)
            RemComp<ActiveMassDriverComponent>(entity.Owner);
        else if (entity.Comp.Mode == MassDriverMode.Auto)
            EnsureComp<ActiveMassDriverComponent>(entity.Owner);
    }

    /// <summary>
    /// Update only active mass drivers, so we have it more optimized than conveyors
    /// </summary>
    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<ActiveMassDriverComponent, MassDriverComponent>();

        while (query.MoveNext(out var uid, out var activeMassDriver, out var massDriver))
        {
            if (_timing.CurTime < activeMassDriver.NextUpdateTime
                || (activeMassDriver.NextThrowTime != TimeSpan.Zero && _timing.CurTime < activeMassDriver.NextThrowTime))
                continue;

            activeMassDriver.NextUpdateTime = _timing.CurTime + activeMassDriver.UpdateDelay;

            _targets.Clear();
            _lookup.GetEntitiesIntersecting(uid, _targets);

            // Remove anchored entities since we can't throw them
            _targets.RemoveWhere(_isAnchored);
            if (_targets.Count == 0)
            {
                // Disable mass driver if we throw all entities
                if (activeMassDriver.NextThrowTime != TimeSpan.Zero)
                {
                    activeMassDriver.NextThrowTime = TimeSpan.Zero;
                    EndLaunch((uid, massDriver));
                }
                if (massDriver.Mode == MassDriverMode.Manual)
                    RemCompDeferred<ActiveMassDriverComponent>(uid);
                continue;
            }

            // If we find first entity, charge mass driver(wait n seconds setuped in ThrowDelay)
            if (activeMassDriver.NextThrowTime == TimeSpan.Zero)
            {
                activeMassDriver.NextThrowTime = _timing.CurTime + massDriver.ThrowDelay;
                continue;
            }

            // Time to throw entities
            ChangePowerLoad(uid, massDriver, massDriver.LaunchPowerLoad);
            _appearance.SetData(uid, MassDriverVisuals.Launching, true);

            ThrowEntities((uid, massDriver), _targets);

            if (TryComp<AmbientSoundComponent>(uid, out var ambientSound))
                _audioSystem.SetAmbience(uid, true, ambientSound);
        }
    }

    /// <summary>
    ///     Puts the driver back to its idle sound, look and power load. Does nothing to one that is not launching.
    /// </summary>
    protected void EndLaunch(Entity<MassDriverComponent> entity)
    {
        _audioSystem.SetAmbience(entity.Owner, false);
        _appearance.SetData(entity.Owner, MassDriverVisuals.Launching, false);
        ChangePowerLoad(entity.Owner, entity.Comp, entity.Comp.MassDriverPowerLoad);
    }

    /// <summary>
    ///     Throws every target the way the driver faces. Each one after the first takes from the distance and the speed,
    ///         but never below the driver's minimums: a full driver throws weakly, not backwards.
    /// </summary>
    private void ThrowEntities(Entity<MassDriverComponent> entity, HashSet<EntityUid> targets)
    {
        var massDriverComponent = entity.Comp;
        var crowding = massDriverComponent.ThrowCountDelta * (targets.Count - 1);
        var distance = MathF.Max(massDriverComponent.CurrentThrowDistance - crowding, massDriverComponent.MinThrowDistance);
        var speed = massDriverComponent.Hacked
            ? massDriverComponent.HackedSpeedRewrite
            : MathF.Max(massDriverComponent.CurrentThrowSpeed - crowding, massDriverComponent.MinThrowSpeed);

        var transformComponent = Transform(entity.Owner);
        var destination = transformComponent.Coordinates.Offset(transformComponent.LocalRotation.ToWorldVec() * distance);

        foreach (var targetUid in targets)
            _throwing.TryThrow(targetUid, destination, speed);
    }

    public abstract void ChangePowerLoad(EntityUid uid, MassDriverComponent component, float powerLoad); // Server side implementation only

    #endregion

}
