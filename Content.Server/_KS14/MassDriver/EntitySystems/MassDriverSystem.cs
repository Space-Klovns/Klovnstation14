using Content.Server.Power.EntitySystems;
using Content.Shared._KS14.MassDriver.Components;
using Content.Shared._KS14.MassDriver.EntitySystems;
using Content.Shared._KS14.MassDriver;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Audio;
using Content.Shared.DeviceLinking.Events;
using Content.Shared.Power;
using Content.Shared.Throwing;
using Robust.Shared.Timing;

namespace Content.Server._KS14.MassDriver.EntitySystems;

public sealed partial class MassDriverSystem : SharedMassDriverSystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ThrowingSystem _throwing = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedAmbientSoundSystem _audioSystem = default!;
    [Dependency] private PowerReceiverSystem _powerReceiver = default!;

    private readonly HashSet<EntityUid> _targets = new();

    // Cached: a lambda written at the call site captures this and allocates a delegate for every active driver.
    private Predicate<EntityUid> _isAnchored = default!;

    public override void Initialize()
    {
        base.Initialize();

        _isAnchored = target => Transform(target).Anchored;
    }

    #region DeviceLinking

    /// <summary>
    /// Handle new link to add mass driver in mass driver console component
    /// </summary>
    /// <param name="uid">Mass Driver Console</param>
    /// <param name="component">Mass Driver Console Component</param>
    /// <param name="args">Event arguments</param>
    [SubscribeLocalEvent]
    private void OnNewLink(EntityUid uid, MassDriverConsoleComponent component, NewLinkEvent args)
    {
        if (!TryComp<MassDriverComponent>(args.Sink, out var driver))
            return;

        component.MassDrivers.Add(args.Sink);

        driver.Console = uid;
        Dirty(uid, component);
    }

    // One link to a driver per console: its second input would list it again. Refused rather than merged, as unlinking
    //      one input would then drop a driver the other still links.
    [SubscribeLocalEvent]
    private void OnLinkAttempt(Entity<MassDriverConsoleComponent> console, ref LinkAttemptEvent args)
    {
        if (args.Source != console.Owner || !console.Comp.MassDrivers.Contains(args.Sink))
            return;

        args.KsRefusalReason = KsPopupMessage.Create("ks-mass-driver-link-refused-already-linked");
        args.Cancel();
    }

    /// <summary>
    /// Handle disconnecting to remove mass driver from mass driver console component
    /// </summary>
    /// <param name="uid">Mass Driver Console</param>
    /// <param name="component">Mass Driver Console Component</param>
    /// <param name="args">Event arguments</param>
    [SubscribeLocalEvent]
    private void OnPortDisconnected(EntityUid uid, MassDriverConsoleComponent component, PortDisconnectedEvent args)
    {
        if (args.Port != component.LinkingPort || !component.MassDrivers.Contains(args.Sink))
            return;

        if (TryComp<MassDriverComponent>(args.Sink, out var driver))
            driver.Console = null;

        component.MassDrivers.Remove(args.Sink);
        Dirty(uid, component);
    }

    /// <summary>
    /// Handle signal receive, for launch some objects.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnSignalReceived(Entity<MassDriverComponent> entity, ref SignalReceivedEvent args)
    {
        if (args.Port == entity.Comp.LaunchPort && entity.Comp.Mode == MassDriverMode.Manual)
            TryStart(entity.Owner);
    }

    #endregion

    #region Logic

    /// <summary>
    ///     Sets the driver running, unless it has no power.
    /// </summary>
    private void TryStart(EntityUid driverUid)
    {
        if (HasComp<MassDriverComponent>(driverUid) && _powerReceiver.IsPowered(driverUid))
            EnsureComp<ActiveMassDriverComponent>(driverUid);
    }

    /// <summary>
    ///     However the driver stops, by its mode, its power or having nothing left to throw, its launch ends with it.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnActiveShutdown(Entity<ActiveMassDriverComponent> entity, ref ComponentShutdown args)
    {
        if (!TerminatingOrDeleted(entity.Owner) && TryComp<MassDriverComponent>(entity.Owner, out var massDriverComponent))
            EndLaunch((entity.Owner, massDriverComponent));
    }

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
            _powerReceiver.SetLoad(uid, massDriver.LaunchPowerLoad);
            _appearance.SetData(uid, MassDriverVisuals.Launching, true);

            ThrowEntities((uid, massDriver), _targets);

            if (TryComp<AmbientSoundComponent>(uid, out var ambientSound))
                _audioSystem.SetAmbience(uid, true, ambientSound);
        }
    }

    /// <summary>
    ///     Puts the driver back to its idle sound, look and power load. Does nothing to one that is not launching.
    /// </summary>
    private void EndLaunch(Entity<MassDriverComponent> entity)
    {
        _audioSystem.SetAmbience(entity.Owner, false);
        _appearance.SetData(entity.Owner, MassDriverVisuals.Launching, false);
        _powerReceiver.SetLoad(entity.Owner, entity.Comp.MassDriverPowerLoad);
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

    #endregion

    #region UI

    protected override void OnDriverModeChanged(Entity<MassDriverComponent> driver)
    {
        if (driver.Comp.Mode == MassDriverMode.Auto)
            TryStart(driver.Owner);
        else
            RemComp<ActiveMassDriverComponent>(driver.Owner);
    }

    /// <summary>
    /// Handle launch button, so we can launch entity
    /// </summary>
    [SubscribeLocalEvent]
    private void OnLaunch(Entity<MassDriverConsoleComponent> console, ref MassDriverLaunchMessage args)
    {
        foreach (var massDriverUid in console.Comp.MassDrivers)
            TryStart(massDriverUid);
    }

    #endregion
}
