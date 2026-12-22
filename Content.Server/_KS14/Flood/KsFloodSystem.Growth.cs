using Content.Shared.ActionBlocker;
using Content.Shared.Standing;
using Content.Shared.Jittering;
using Content.Shared._KS14.Flood;

namespace Content.Server._KS14.Flood;

public sealed partial class KsFloodSystem
{
    [Dependency] private SharedJitteringSystem _jitter = default!;
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private StandingStateSystem _standing = default!;

    private void RunHiveActions(EntityUid uid, KsFloodFormComponent form)
    {
        var canAct = _blocker.CanInteract(uid, null);
        foreach (var action in _actions.GetActions(uid))
        {
            if (!_actions.ValidAction(action) ||
                _actions.GetEvent(action.Owner) is not KsFloodActionEvent ev ||
                ev.Ability is not (FloodAbility.Infectors or FloodAbility.Builders))
                continue;

            if (ev.Ability == FloodAbility.Builders && !NeedsBuilder(uid))
                continue;

            // A fresh AI waits one production cycle. Ghosts taking over the
            // same body inherit the remaining delay on the granted action.
            if (ev.Ability == FloodAbility.Infectors && !form.ProductionStarted)
                _actions.StartUseDelay((action, action));
            else if (canAct)
                _actions.PerformAction(uid, action, ev, predicted: false);
        }
    }

    private bool NeedsBuilder(EntityUid uid)
    {
        var count = 0;
        foreach (var other in _lookup.GetEntitiesInRange(Transform(uid).Coordinates, 5f))
        {
            if (TryComp<KsFloodFormComponent>(other, out var ally) && ally.Form == FloodForm.Constructor &&
                State.IsAlive(other) && ++count >= 2)
                return false;
        }

        return true;
    }

    protected override bool TryChangeHive(EntityUid uid, FloodAbility ability)
    {
        switch (ability)
        {
            case FloodAbility.View:
                return ToggleView(uid);
            case FloodAbility.Reanimate:
                return TryReanimate(uid);
            case FloodAbility.Stalker:
            case FloodAbility.Vanguard:
                // No direct promotion of admin variants or repeat evolution to heal.
                if (!IsBaseCombat(uid) || _hiveSystem.GetState().Stage < (ability == FloodAbility.Stalker ? 1 : 2) ||
                    !CarpetSystem.IsOnCarpet(uid))
                    return false;
                Replace(uid, ability == FloodAbility.Stalker ? "KsFloodStalker" : "KsFloodVanguard");
                return true;
            case FloodAbility.Constructor:
                Replace(uid, Constructor);
                return true;
            case FloodAbility.Carrier:
                Replace(uid, Carrier);
                return true;
            case FloodAbility.Overseer when _leadershipSystem.CanLead():
                Replace(uid, Overseer);
                return true;
            case FloodAbility.Infectors when _hiveSystem.CanSpawn(infectors: true):
                SpawnAtPosition(Infector, Transform(Comp<KsFloodFormComponent>(uid).View ?? uid).Coordinates);
                return true;
            case FloodAbility.Builders when _hiveSystem.CanSpawn(infectors: false):
                SpawnAtPosition(Constructor, Transform(Comp<KsFloodFormComponent>(uid).View ?? uid).Coordinates);
                return true;
            default:
                return false;
        }
    }

    // A conversion can add components of the very type being enumerated.
    // Process a stable batch each tick.
    private readonly List<(EntityUid, KsFloodFormComponent)> _forms = new();

    private void SnapshotForms()
    {
        _forms.Clear();
        var query = EntityQueryEnumerator<KsFloodFormComponent>();
        while (query.MoveNext(out var uid, out var form))
            _forms.Add((uid, form));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _time.CurTime;
        if (now < _nextUpdate)
            return;

        _nextUpdate = now + TimeSpan.FromSeconds(0.5);
        UpdateScouts(now);
        if (now >= _nextCoordination)
        {
            _nextCoordination = now + TimeSpan.FromSeconds(2);
            CoordinateHive();
        }

        SnapshotForms();
        foreach (var (uid, form) in _forms)
        {
            if (EntityManager.IsQueuedForDeletion(uid) || !State.IsAlive(uid))
                continue;

            if (form.View is { } view && (TerminatingOrDeleted(view) || !CarpetSystem.IsOnCarpet(view) ||
                !CarpetSystem.IsOnCarpet(uid) || Containers.IsEntityOrParentInContainer(uid)))
                EndView(uid, form);

            if (form.Form == FloodForm.Infector)
                UpdateInfector((uid, form), now);
            else if (form.Form == FloodForm.Combat)
                UpdateCombat(uid, form, now);

            if (TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid))
                continue;

            if (now < form.NextBuild || Containers.IsEntityOrParentInContainer(uid))
                continue;

            form.NextBuild = now + TimeSpan.FromSeconds(5);
            if (!Buckle.IsBuckled(uid) && !_standing.IsDown(uid) && CarpetSystem.IsOnCarpet(uid))
                _damage.HealEvenly(uid, -2.5f);

            if (form.Form is FloodForm.Constructor or FloodForm.Overseer)
            {
                if (IsAutonomous(uid))
                    RunHiveActions(uid, form);

                form.ProductionStarted = true;
            }
        }
    }
}
