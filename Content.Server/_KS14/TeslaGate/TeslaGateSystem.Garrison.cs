using Content.Shared._KS14.TeslaGate;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;

namespace Content.Server._KS14.TeslaGate;

// Garrison standby: gates stand down for living garrison mobs nearby, and arm again once they are gone.
public sealed partial class TeslaGateSystem
{
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private NpcFactionSystem _npcFactionSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;

    private readonly HashSet<Entity<NpcFactionMemberComponent>> _nearbyFactionMembers = [];

    /// <returns>Whether the gate is currently not allowed to shock because of its garrison.</returns>
    private bool UpdateGarrison(Entity<TeslaGateComponent, TeslaGateGarrisonComponent> teslaGate, bool canShock)
    {
        var garrisonComponent = teslaGate.Comp2;
        var currentTime = _gameTiming.CurTime;

        if (!canShock)
        {
            // Off or unpowered: nothing to stand down from, and the pulse cycle restarts when it comes back anyway.
            SetGarrisonPhase(teslaGate, TeslaGateGarrisonPhase.Live, playSound: false);
            garrisonComponent.GarrisonPresent = false;
            garrisonComponent.NextCheckTime = TimeSpan.Zero;
            return false;
        }

        // Not event-driven: there is no event for "a faction member came within N tiles", and moving mobs would need a
        // trigger fixture per gate. A throttled range lookup is cheaper than that.
        if (currentTime >= garrisonComponent.NextCheckTime)
        {
            garrisonComponent.NextCheckTime = currentTime + garrisonComponent.CheckInterval;
            garrisonComponent.GarrisonPresent = IsGarrisonNearby(teslaGate);

            if (garrisonComponent.GarrisonPresent)
            {
                // Hold is already standby, so only coming from Live or Telegraph announces itself.
                SetGarrisonPhase(
                    teslaGate,
                    TeslaGateGarrisonPhase.Standby,
                    playSound: garrisonComponent.Phase is TeslaGateGarrisonPhase.Live or TeslaGateGarrisonPhase.Telegraph);
            }
            else if (garrisonComponent.Phase == TeslaGateGarrisonPhase.Standby)
            {
                SetGarrisonPhase(teslaGate, TeslaGateGarrisonPhase.Hold, playSound: false);
                garrisonComponent.PhaseEndTime = currentTime + garrisonComponent.HoldTime;
            }
        }

        if (garrisonComponent.Phase == TeslaGateGarrisonPhase.Hold && currentTime >= garrisonComponent.PhaseEndTime)
        {
            SetGarrisonPhase(teslaGate, TeslaGateGarrisonPhase.Telegraph, playSound: true);
            garrisonComponent.PhaseEndTime = currentTime + garrisonComponent.TelegraphTime;
        }
        else if (garrisonComponent.Phase == TeslaGateGarrisonPhase.Telegraph && currentTime >= garrisonComponent.PhaseEndTime)
        {
            SetGarrisonPhase(teslaGate, TeslaGateGarrisonPhase.Live, playSound: false);
            ResetAccumulator(teslaGate.Comp1);
        }

        return garrisonComponent.Phase != TeslaGateGarrisonPhase.Live;
    }

    private bool IsGarrisonNearby(Entity<TeslaGateComponent, TeslaGateGarrisonComponent> teslaGate)
    {
        _nearbyFactionMembers.Clear();
        _entityLookupSystem.GetEntitiesInRange(Transform(teslaGate.Owner).Coordinates, teslaGate.Comp2.DetectionRadius, _nearbyFactionMembers);

        foreach (var member in _nearbyFactionMembers)
        {
            if (_mobStateSystem.IsAlive(member.Owner) &&
                _npcFactionSystem.IsMemberOfAny((member.Owner, member.Comp), teslaGate.Comp2.Factions))
                return true;
        }

        return false;
    }

    private void SetGarrisonPhase(Entity<TeslaGateComponent, TeslaGateGarrisonComponent> teslaGate, TeslaGateGarrisonPhase phase, bool playSound)
    {
        var garrisonComponent = teslaGate.Comp2;
        var changed = garrisonComponent.Phase != phase;
        garrisonComponent.Phase = phase;

        if (changed)
        {
            var visualState = phase switch
            {
                TeslaGateGarrisonPhase.Live => TeslaGateGarrisonVisualState.Live,
                TeslaGateGarrisonPhase.Telegraph => TeslaGateGarrisonVisualState.Telegraph,
                _ => TeslaGateGarrisonVisualState.Standby,
            };
            _appearanceSystem.SetData(teslaGate.Owner, TeslaGateGarrisonVisuals.State, visualState);
        }

        if (!playSound)
            return;

        AudioSystem.PlayPvs(phase == TeslaGateGarrisonPhase.Telegraph ? garrisonComponent.TelegraphSound : garrisonComponent.StandbySound, teslaGate.Owner);
    }

    /// <summary>
    ///     Whether the gate is, or will be at its next pulse, able to shock: switched on, powered, not standing down, and
    ///         with its safety wire intact (or already mid-shock).
    /// </summary>
    /// <param name="ignoreStandby">
    ///     Count a gate standing down for its garrison as armed: it arms again moments after the garrison has gone, and
    ///         to anyone else it is as good as live.
    /// </param>
    public bool IsArmed(Entity<TeslaGateComponent> teslaGate, bool ignoreStandby = false)
    {
        if (!teslaGate.Comp.Enabled || !CanStartWork(teslaGate.Owner))
            return false;

        if (!ignoreStandby &&
            _garrisonQuery.TryComp(teslaGate.Owner, out var garrisonComponent) &&
            garrisonComponent.Phase != TeslaGateGarrisonPhase.Live)
            return false;

        return !teslaGate.Comp.IsTimerWireCut || teslaGate.Comp.CurrentlyShocking;
    }
}
