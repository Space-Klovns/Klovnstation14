using Content.Shared.Alert;
using Content.Shared.FixedPoint;
using Content.Shared.Mech.Components;
using Content.Shared.Power;
using Content.Shared.Power.Components;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Rounding;
using Robust.Shared.Timing;
using Robust.Shared.Prototypes;

namespace Content.Server.Mech.Systems;

// A mech keeps a copy of its battery's charge (MechComponent.Energy) and shows its pilot an alert for it.
public sealed partial class MechSystem
{
    [Dependency] private AlertsSystem _alertsSystem = default!;
    [Dependency] private IGameTiming _ksGameTiming = default!;

    private static readonly ProtoId<AlertPrototype> KsBatteryAlert = "KsMechBattery";
    private static readonly ProtoId<AlertPrototype> KsBatteryEmptyAlert = "KsMechBatteryEmpty";
    private static readonly ProtoId<AlertPrototype> KsBatteryNoneAlert = "KsMechBatteryNone";
    private static readonly ProtoId<AlertCategoryPrototype> KsBatteryCategory = "KsMechBattery";

    /// <summary>
    ///     How often the copy of a charging or draining battery's charge is brought up to date. Those batteries change
    ///         charge without raising <see cref="ChargeChangedEvent"/>.
    /// </summary>
    private static readonly TimeSpan KsEnergySyncInterval = TimeSpan.FromSeconds(0.5);

    private TimeSpan _ksNextEnergySync;

    /// <summary>
    ///     The mech's battery was charged or drained by something other than the mech: a charger, an EMP, a
    ///         rejuvenate. The mech's copy follows it.
    /// </summary>
    [SubscribeLocalEvent]
    private void KsOnBatteryChargeChanged(Entity<BatteryComponent> battery, ref ChargeChangedEvent args)
    {
        // Cheapest rejection first: most batteries are not in a container, let alone a mech's.
        if (!_container.TryGetContainingContainer(battery.Owner, out var container) ||
            !TryComp<MechComponent>(container.Owner, out var mechComponent) ||
            container != mechComponent.BatterySlot)
            return;

        KsSyncEnergy((container.Owner, mechComponent), battery);
    }

    /// <summary>
    ///     A battery with a charge rate (a self-recharging cell) grows without any event, so the mech's copy of its
    ///         charge is read again on a timer.
    /// </summary>
    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_ksGameTiming.CurTime < _ksNextEnergySync)
            return;

        _ksNextEnergySync = _ksGameTiming.CurTime + KsEnergySyncInterval;

        var query = EntityQueryEnumerator<MechComponent>();
        while (query.MoveNext(out var uid, out var mechComponent))
        {
            if (mechComponent.BatterySlot.ContainedEntity is not { } batteryUid ||
                !TryComp<BatteryComponent>(batteryUid, out var batteryComponent) ||
                batteryComponent.ChargeRate == 0f)
                continue;

            KsSyncEnergy((uid, mechComponent), (batteryUid, batteryComponent));
        }
    }

    private void KsSyncEnergy(Entity<MechComponent> mech, Entity<BatteryComponent> battery)
    {
        var energy = FixedPoint2.New(_battery.GetCharge(battery.AsNullable()));
        var maxEnergy = FixedPoint2.New(battery.Comp.MaxCharge);
        if (mech.Comp.Energy != energy || mech.Comp.MaxEnergy != maxEnergy)
        {
            mech.Comp.Energy = energy;
            mech.Comp.MaxEnergy = maxEnergy;
            Dirty(mech);
            Vehicle.RefreshCanRun(mech.Owner);
            UpdateUserInterface(mech.Owner, mech.Comp);
        }

        KsRefreshBatteryAlert(mech);
    }

    protected override void KsOnOperatorChanged(Entity<MechComponent> mech, EntityUid? oldOperator, EntityUid? newOperator)
    {
        if (oldOperator is { } oldPilot)
            _alertsSystem.ClearAlertCategory(oldPilot, KsBatteryCategory);

        KsRefreshBatteryAlert(mech, newOperator);
    }

    private void KsRefreshBatteryAlert(Entity<MechComponent> mech, EntityUid? pilot = null)
    {
        pilot ??= Vehicle.GetOperatorOrNull(mech.Owner);
        if (pilot is not { } pilotUid)
            return;

        if (mech.Comp.BatterySlot.ContainedEntity == null)
        {
            _alertsSystem.ShowAlert(pilotUid, KsBatteryNoneAlert);
            return;
        }

        if (mech.Comp.Energy <= 0)
        {
            _alertsSystem.ShowAlert(pilotUid, KsBatteryEmptyAlert);
            return;
        }

        // The alert's own number of severities decides the thresholds, so the YAML and the code can't drift.
        if (!_alertsSystem.TryGet(KsBatteryAlert, out var alertPrototype))
            return;

        var levels = alertPrototype.MaxSeverity + 1;
        var fraction = (float)mech.Comp.Energy / (float)mech.Comp.MaxEnergy;
        var level = Math.Clamp((int)(fraction * levels), 0, levels - 1);
        var severity = (short)(levels - 1 - level);

        if (severity == 0)
            _alertsSystem.ClearAlertCategory(pilotUid, KsBatteryCategory);
        else
            _alertsSystem.ShowAlert(pilotUid, KsBatteryAlert, severity);
    }
}
