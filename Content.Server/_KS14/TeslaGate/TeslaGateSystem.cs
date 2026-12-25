using Content.Shared._KS14.TeslaGate;
using Content.Shared.Damage;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;
using System.Runtime.CompilerServices;
using Content.Server.AlertLevel;
using DependencyAttribute = Robust.Shared.IoC.DependencyAttribute;
using Content.Shared.Damage.Systems;
using Content.Shared.Station;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.NPC.Dangers;
using Content.Server.NPC.Pathfinding;

namespace Content.Server._KS14.TeslaGate;

public sealed partial class TeslaGateSystem : SharedTeslaGateSystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private SharedStationSystem _stationSystem = default!;
    [Dependency] private PathfindingSystem _pathfindingSystem = default!;

    [Dependency] private EntityQuery<TeslaGateGarrisonComponent> _garrisonQuery = default!;
    [Dependency] private EntityQuery<NpcTileDangerComponent> _tileDangerQuery = default!;
    [Dependency] private EntityQuery<KsRaidFacilityComponent> _raidFacilityQuery = default!;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<TeslaGateComponent>();
        while (query.MoveNext(out var uid, out var teslaGateComponent))
        {
            var teslaGate = (uid, teslaGateComponent);
            var canShock = CanWork(uid, teslaGateComponent, out var canStart);

            var onStandby = false;
            if (_garrisonQuery.TryComp(uid, out var garrisonComponent))
                onStandby = UpdateGarrison((uid, teslaGateComponent, garrisonComponent), canShock);

            UpdateNpcDanger(teslaGate, garrisonComponent);

            // Power loss, a switch-off or a standing-down garrison must always end a shock, even with the safety wire cut.
            if (teslaGateComponent.CurrentlyShocking && (!canShock || onStandby))
            {
                QuitZappinEmAll(teslaGate);
                continue;
            }

            if (teslaGateComponent.IsTimerWireCut)
                continue;

            if (teslaGateComponent.CurrentlyShocking)
            {
                if (IsFinishedShocking(teslaGateComponent))
                    QuitZappinEmAll(teslaGate);

                continue;
            }

            if (!canStart || onStandby)
                continue;

            if (_gameTiming.CurTime < teslaGateComponent.NextPulse)
                continue;

            if (canShock)
                ZapEmAll(teslaGate);
        }
    }

    /// <summary>
    ///     Keeps the gate's tile an impassable danger to NPCs while it is armed, standby for the garrison included: to
    ///         anyone else it is as good as live, and may be by the time they reach it. The garrison's own factions are
    ///         exempt, so they path through and it stands down as they come. Here rather than on each change: power, the
    ///         switch, the wires and the shock cycle all arm and disarm it, and this loop already looks at all of them.
    /// </summary>
    private void UpdateNpcDanger(Entity<TeslaGateComponent> teslaGate, TeslaGateGarrisonComponent? garrisonComponent)
    {
        var dangers = IsArmed(teslaGate, ignoreStandby: true) ? NpcTileDangerKind.Shock : NpcTileDangerKind.None;

        if (_tileDangerQuery.TryComp(teslaGate.Owner, out var tileDangerComponent))
        {
            // Does nothing unless it armed or disarmed.
            _pathfindingSystem.SetTileDangers((teslaGate.Owner, tileDangerComponent), dangers);
            return;
        }

        // Added when first armed, not at spawn: most gates on a station never are.
        if (dangers == NpcTileDangerKind.None)
            return;

        tileDangerComponent = AddComp<NpcTileDangerComponent>(teslaGate.Owner);

        if (garrisonComponent != null)
            tileDangerComponent.ExemptFactions.UnionWith(garrisonComponent.Factions);

        _pathfindingSystem.SetTileDangers((teslaGate.Owner, tileDangerComponent), dangers);
    }

    // HELP
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool CanWork(EntityUid uid, TeslaGateComponent teslaGateComponent, out bool canStart)
    {
        canStart = CanStartWork(uid);
        if (!teslaGateComponent.Enabled)
            return false;

        if (!canStart)
            return false;

        return true;
    }

    private void ZapEmAll(Entity<TeslaGateComponent> teslaGate)
    {
        var (uid, teslaGateComponent) = teslaGate;
        teslaGateComponent.LastShockTime = _gameTiming.CurTime;
        teslaGateComponent.NextPulse = _gameTiming.CurTime + GetPulseInterval(teslaGateComponent);

        AudioSystem.PlayPvs(teslaGateComponent.ShockSound, uid);

        UpdateAppearance(teslaGate, true);
        Dirty(teslaGate);

        teslaGateComponent.CurrentlyShocking = true;
        foreach (var entity in _physicsSystem.GetContactingEntities(uid))
            CollideAct(teslaGateComponent, entity);
    }

    private void QuitZappinEmAll(Entity<TeslaGateComponent> teslaGate)
    {
        var (uid, teslaGateComponent) = teslaGate;

        teslaGateComponent.CurrentlyShocking = false;
        teslaGateComponent.ThingsBeingShocked.Clear();

        UpdateAppearance(teslaGate, false);
        Dirty(teslaGate);

        AudioSystem.PlayPvs(teslaGateComponent.StartingSound, uid);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Zap(EntityUid uid, DamageSpecifier damage)
    {
        _damageableSystem.TryChangeDamage(uid, damage, ignoreResistances: true);
    }

    private void CollideAct(TeslaGateComponent teslaGateComponent, EntityUid otherEntity)
    {
        if (!teslaGateComponent.ThingsBeingShocked.Add(GetNetEntity(otherEntity)))
            return;

        Zap(otherEntity, teslaGateComponent.ShockDamage);
    }

    [SubscribeLocalEvent]
    private void OnGateStartCollide(Entity<TeslaGateComponent> teslaGate, ref StartCollideEvent args)
    {
        if (teslaGate.Comp.CurrentlyShocking)
            CollideAct(teslaGate, args.OtherEntity);
    }

    [SubscribeLocalEvent]
    private void OnAlertLevelChanged(AlertLevelChangedEvent alertEvent)
    {
        if (!TryComp<AlertLevelComponent>(alertEvent.Station, out var _))
            return;

        var alertLevel = alertEvent.AlertLevel;
        var alertStation = alertEvent.Station;

        var query = EntityQueryEnumerator<TeslaGateComponent>();
        while (query.MoveNext(out var uid, out var teslaGateComponent))
        {
            var teslaGate = (uid, teslaGateComponent);

            // Another station's gates follow that station's alert level; raid facility gates follow none. A gate on no
            //      station's grid (a shuttle, a split-off piece) follows any, as gates always have.
            if (_stationSystem.GetOwningStation(uid) is { } owningStation && owningStation != alertStation ||
                Transform(uid).GridUid is { } gridUid && _raidFacilityQuery.HasComp(gridUid))
                continue;

            if (teslaGateComponent.IsForceHacked)
                continue;

            if (teslaGateComponent.EnabledAlertLevels.Contains(alertLevel))
                Enable(teslaGate);
            else
                Disable(teslaGate);
        }
    }
}
