using Content.Shared._KS14.MassDriver.Components;

namespace Content.Shared._KS14.MassDriver.EntitySystems;

/// <summary>
///     The drivers' settings, which the console predicts. Running them is the server's alone.
/// </summary>
public abstract partial class SharedMassDriverSystem : EntitySystem
{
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
}
