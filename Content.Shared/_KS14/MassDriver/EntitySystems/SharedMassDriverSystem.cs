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

    #region Logic

    /// <summary>
    /// Handle power changing to disable or enable mass driver, so it can't work without power
    /// </summary>
    /// <param name="uid">Mass Driver</param>
    /// <param name="component">Mass Driver Component</param>
    /// <param name="args">Event arguments</param>
    [SubscribeLocalEvent]
    private void OnPowerChanged(EntityUid uid, MassDriverComponent component, ref PowerChangedEvent args)
    {
        if (component.Mode != MassDriverMode.Auto)
            return;

        var hasComp = HasComp<ActiveMassDriverComponent>(uid);
        if (hasComp && !args.Powered)
            RemComp<ActiveMassDriverComponent>(uid);
        else if (!hasComp && args.Powered)
            EnsureComp<ActiveMassDriverComponent>(uid);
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
            int entitiesCount = _targets.Count;

            if (entitiesCount == 0)
            {
                // Disable mass driver if we throw all entities
                if (activeMassDriver.NextThrowTime != TimeSpan.Zero)
                {
                    if (TryComp<AmbientSoundComponent>(uid, out var ambient))
                        _audioSystem.SetAmbience(uid, false, ambient);
                    activeMassDriver.NextThrowTime = TimeSpan.Zero;
                    _appearance.SetData(uid, MassDriverVisuals.Launching, false);
                    ChangePowerLoad(uid, massDriver, massDriver.MassDriverPowerLoad);
                }
                if (massDriver.Mode == MassDriverMode.Manual)
                    RemComp<ActiveMassDriverComponent>(uid);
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

            ThrowEntities(uid, massDriver, _targets, entitiesCount);

            if (TryComp<AmbientSoundComponent>(uid, out var ambientSound))
                _audioSystem.SetAmbience(uid, true, ambientSound);
        }
    }

    /// <summary>
    /// Throws All entities in list.
    /// </summary>
    /// <param name="massDriver">Mass Driver</param>
    /// <param name="massDriverComponent">Mass Driver Component</param>
    /// <param name="targets">Targets List</param>
    /// <param name="targetCount">Count of target(added, because we can ignore some targets like anchored, etc.)</param>
    private void ThrowEntities(EntityUid massDriver, MassDriverComponent massDriverComponent, HashSet<EntityUid> targets, int targetCount)
    {
        var xform = Transform(massDriver);
        var throwing = xform.LocalRotation.ToWorldVec() * (massDriverComponent.CurrentThrowDistance - (massDriverComponent.ThrowCountDelta * (targets.Count - 1)));
        var direction = xform.Coordinates.Offset(throwing);
        var speed = massDriverComponent.Hacked ? massDriverComponent.HackedSpeedRewrite : massDriverComponent.CurrentThrowSpeed - (massDriverComponent.ThrowCountDelta * (targetCount - 1));

        foreach (var entity in targets)
            _throwing.TryThrow(entity, direction, speed);
    }

    public abstract void ChangePowerLoad(EntityUid uid, MassDriverComponent component, float powerLoad); // Server side implementation only

    #endregion

}
