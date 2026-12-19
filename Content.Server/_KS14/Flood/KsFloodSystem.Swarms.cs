using Content.Shared.Damage.Components;
using Content.Shared.Mobs;
using Content.Shared._KS14.Flood;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Flood;

public sealed partial class KsFloodSystem
{
    [Dependency] private SharedAppearanceSystem _appearance = default!;

    private static readonly EntProtoId Remains = "PuddleBloodSmall";
    private const int MaxSwarm = 6;

    private bool IsAutonomous(EntityUid uid)
        => !HasComp<ActorComponent>(uid) && !_mind.TryGetMind(uid, out _, out _);

    private bool CanMerge(EntityUid uid, KsFloodFormComponent form, TimeSpan now)
    {
        return form.Form == FloodForm.Infector && form.Members < MaxSwarm && form.Host == null &&
               form.NextMerge <= now && form.NextBite <= now && State.IsAlive(uid) &&
               !EntityManager.IsQueuedForDeletion(uid) && IsAutonomous(uid) && !Buckle.IsBuckled(uid) &&
               !Containers.IsEntityInContainer(uid);
    }

    private void TryMerge(EntityUid uid, KsFloodFormComponent form, TimeSpan now)
    {
        if (!CanMerge(uid, form, now))
            return;

        form.NextMerge = now + TimeSpan.FromSeconds(3);
        foreach (var other in _lookup.GetEntitiesInRange(Transform(uid).Coordinates, 1f))
        {
            if (other == uid || !TryComp<KsFloodFormComponent>(other, out var candidate) ||
                !CanMerge(other, candidate, now) || form.Members + candidate.Members > MaxSwarm ||
                !_interaction.InRangeUnobstructed(uid, other, 1f))
                continue;

            // Pool the remaining health, not just the maximum. Merging two
            // wounded groups must not heal them or reset their damage.
            var maximum = _thresholds.GetThresholdForState(uid, MobState.Dead) +
                          _thresholds.GetThresholdForState(other, MobState.Dead);
            var wounds = _damage.GetPositiveDamage((uid, Comp<DamageableComponent>(uid))) +
                         _damage.GetPositiveDamage((other, Comp<DamageableComponent>(other)));
            form.Members += candidate.Members;
            QueueDel(other);
            _thresholds.SetMobStateThreshold(uid, maximum, MobState.Dead);
            _damage.SetDamage(uid, wounds);
            TrimSwarm(uid, form);
            UpdateSwarmLayers(uid, form.Members);
            return;
        }
    }

    private void TrimSwarm(EntityUid uid, KsFloodFormComponent form)
    {
        if (form.Members <= 1)
            return;

        var maximum = _thresholds.GetThresholdForState(uid, MobState.Dead);
        var perMember = maximum / (float)form.Members;
        var wounds = _damage.GetPositiveDamage((uid, Comp<DamageableComponent>(uid))).GetTotal();
        if (perMember <= 0 || wounds < perMember || wounds >= maximum)
            return;

        var lost = Math.Min(form.Members - 1, (wounds / perMember).Int());
        form.Members -= lost;
        // Remove the lost members' wounds before reducing the death threshold
        // so the survivors never briefly enter the dead state.
        _damage.HealEvenly(uid, -(perMember * lost));
        _thresholds.SetMobStateThreshold(uid, perMember * form.Members, MobState.Dead);
        UpdateSwarmLayers(uid, form.Members);
        SpawnAtPosition(Remains, Transform(uid).Coordinates);
    }

    private void UpdateSwarmLayers(EntityUid uid, int members)
    {
        _appearance.SetData(uid, KsFloodVisuals.Second, members >= 2);
        _appearance.SetData(uid, KsFloodVisuals.Third, members >= 3);
        _appearance.SetData(uid, KsFloodVisuals.Fourth, members >= 4);
    }
}
