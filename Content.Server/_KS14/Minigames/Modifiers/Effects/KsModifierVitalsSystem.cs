using Content.Server.Explosion.EntitySystems;
using Content.Shared._KS14.Minigames.Modifiers;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Drunk;
using Content.Shared.Explosion;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Minigames.Modifiers.Effects;

/// <summary>
///     A body's health and death modifiers: Health (scaled thresholds), Tenacity (no crit), Regen (heals after a delay),
///         ExplosiveDeath (explodes on death), Wasted (permanent drunkenness) and Xray (no FOV). Server only: these change
///         damage and thresholds the client does not predict.
/// </summary>
public sealed partial class KsModifierVitalsSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private MobThresholdSystem _mobThreshold = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private ExplosionSystem _explosion = default!;
    [Dependency] private SharedDrunkSystem _drunk = default!;
    [Dependency] private SharedEyeSystem _eye = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private static readonly TimeSpan RegenStep = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan WastedTopUpInterval = TimeSpan.FromSeconds(30);
    private static readonly ProtoId<DamageGroupPrototype>[] HealedGroups = ["Brute", "Burn", "Toxin"];

    #region Health

    [SubscribeLocalEvent]
    private void OnHealthStartup(Entity<KsModifierHealthComponent> ent, ref ComponentStartup args)
    {
        if (!TryComp<MobThresholdsComponent>(ent.Owner, out var thresholds))
            return;

        // Read both before writing either: scaling Critical first can collide with the Dead threshold.
        FixedPoint2? critical = null;
        FixedPoint2? dead = null;
        if (_mobThreshold.TryGetThresholdForState(ent.Owner, MobState.Critical, out var criticalThreshold, thresholds))
            critical = criticalThreshold;
        if (_mobThreshold.TryGetThresholdForState(ent.Owner, MobState.Dead, out var deadThreshold, thresholds))
            dead = deadThreshold;

        if (critical is { } criticalValue)
            _mobThreshold.SetMobStateThreshold(ent.Owner, FixedPoint2.New((float) criticalValue * ent.Comp.Value), MobState.Critical, thresholds);
        if (dead is { } deadValue)
            _mobThreshold.SetMobStateThreshold(ent.Owner, FixedPoint2.New((float) deadValue * ent.Comp.Value), MobState.Dead, thresholds);
    }

    #endregion

    #region Tenacity

    // Commutes with Health whichever starts first: both scale or copy the same two numbers.
    [SubscribeLocalEvent]
    private void OnTenacityStartup(Entity<KsModifierTenacityComponent> ent, ref ComponentStartup args)
    {
        if (TryComp<MobThresholdsComponent>(ent.Owner, out var thresholds)
            && _mobThreshold.TryGetThresholdForState(ent.Owner, MobState.Dead, out var dead, thresholds))
        {
            // No crit: the mob goes straight from alive to dead. Setting Critical to the Dead threshold would
            // overwrite the Dead entry at that value, so write Dead back on top of it.
            _mobThreshold.SetMobStateThreshold(ent.Owner, dead.Value, MobState.Critical, thresholds);
            _mobThreshold.SetMobStateThreshold(ent.Owner, dead.Value, MobState.Dead, thresholds);
        }

        RemComp<SlowOnDamageComponent>(ent.Owner);
    }

    #endregion

    #region Regen

    // DamageChangedEvent is a by-value class event: Entity<T> handlers are not allowed (RA0054).
    [SubscribeLocalEvent]
    private void OnRegenDamage(EntityUid uid, KsModifierRegenComponent component, DamageChangedEvent args)
    {
        if (args.DamageIncreased)
            component.LastDamagedAt = _gameTiming.CurTime;
    }

    private void TickRegen(Entity<KsModifierRegenComponent> ent, TimeSpan now)
    {
        if (_mobState.IsDead(ent.Owner) || now - ent.Comp.LastDamagedAt < ent.Comp.Delay || now < ent.Comp.NextHeal)
            return;

        ent.Comp.NextHeal = now + RegenStep;

        // HealEvenly puts the whole amount on the types actually damaged; a group-wide DamageSpecifier would split it
        //      over every type in the group, healing a gunshot wound a third of the rate.
        var amount = FixedPoint2.New(-ent.Comp.Value);
        foreach (var group in HealedGroups)
            _damageable.HealEvenly(ent.Owner, amount, group);
    }

    #endregion

    #region Explosive death

    [SubscribeLocalEvent]
    private void OnExplosiveDeath(Entity<KsModifierExplosiveDeathComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead || ent.Comp.Exploded)
            return;

        ent.Comp.Exploded = true;
        _explosion.QueueExplosion(
            _transform.GetMapCoordinates(ent.Owner),
            ent.Comp.ExplosionType,
            ent.Comp.TotalIntensity * ent.Comp.Value,
            ent.Comp.Slope,
            ent.Comp.MaxIntensity,
            null);
    }

    #endregion

    #region Wasted

    [SubscribeLocalEvent]
    private void OnWastedStartup(Entity<KsModifierWastedComponent> ent, ref ComponentStartup args)
    {
        _drunk.TryApplyDrunkenness(ent.Owner, TimeSpan.FromSeconds(ent.Comp.Value));
        ent.Comp.NextTopUp = _gameTiming.CurTime + WastedTopUpInterval;
    }

    private void TickWasted(Entity<KsModifierWastedComponent> ent, TimeSpan now)
    {
        if (now < ent.Comp.NextTopUp)
            return;

        ent.Comp.NextTopUp = now + WastedTopUpInterval;
        if (!_mobState.IsDead(ent.Owner))
            _drunk.TryApplyDrunkenness(ent.Owner, WastedTopUpInterval);
    }

    #endregion

    #region X-ray

    // Only a mob with an eye has a field of view to turn off; the modifier may be put on anything.
    [SubscribeLocalEvent]
    private void OnXrayStartup(Entity<KsModifierXrayComponent> ent, ref ComponentStartup args)
    {
        if (TryComp<EyeComponent>(ent, out var eye))
            _eye.SetDrawFov(ent.Owner, false, eye);
    }

    [SubscribeLocalEvent]
    private void OnXrayShutdown(Entity<KsModifierXrayComponent> ent, ref ComponentShutdown args)
    {
        if (!TerminatingOrDeleted(ent) && TryComp<EyeComponent>(ent, out var eye))
            _eye.SetDrawFov(ent.Owner, true, eye);
    }

    #endregion

    public override void Update(float frameTime)
    {
        var now = _gameTiming.CurTime;

        var regenQuery = EntityQueryEnumerator<KsModifierRegenComponent>();
        while (regenQuery.MoveNext(out var uid, out var regen))
            TickRegen((uid, regen), now);

        var wastedQuery = EntityQueryEnumerator<KsModifierWastedComponent>();
        while (wastedQuery.MoveNext(out var uid, out var wasted))
            TickWasted((uid, wasted), now);
    }
}

[RegisterComponent, Access(typeof(KsModifierVitalsSystem))]
public sealed partial class KsModifierHealthComponent : Component, IKsMinigameModifierScaled
{
    [DataField]
    public float Value = 1f;

    float IKsMinigameModifierScaled.ModifierValue { get => Value; set => Value = value; }
}

[RegisterComponent]
public sealed partial class KsModifierTenacityComponent : Component;

[RegisterComponent, AutoGenerateComponentPause, Access(typeof(KsModifierVitalsSystem))]
public sealed partial class KsModifierRegenComponent : Component, IKsMinigameModifierScaled
{
    [DataField]
    public float Value = 2.5f;

    [DataField]
    public TimeSpan Delay = TimeSpan.FromSeconds(4);

    [DataField, AutoPausedField]
    public TimeSpan LastDamagedAt;

    [DataField, AutoPausedField]
    public TimeSpan NextHeal;

    float IKsMinigameModifierScaled.ModifierValue { get => Value; set => Value = value; }
}

[RegisterComponent, Access(typeof(KsModifierVitalsSystem))]
public sealed partial class KsModifierExplosiveDeathComponent : Component, IKsMinigameModifierScaled
{
    [DataField]
    public float Value = 1f;

    [DataField]
    public ProtoId<ExplosionPrototype> ExplosionType = "MicroBomb";

    [DataField]
    public float TotalIntensity = 120f;

    [DataField]
    public float Slope = 5f;

    [DataField]
    public float MaxIntensity = 30f;

    [ViewVariables]
    public bool Exploded;

    float IKsMinigameModifierScaled.ModifierValue { get => Value; set => Value = value; }
}

[RegisterComponent, AutoGenerateComponentPause, Access(typeof(KsModifierVitalsSystem))]
public sealed partial class KsModifierWastedComponent : Component, IKsMinigameModifierScaled
{
    [DataField]
    public float Value = 120f;

    [DataField, AutoPausedField]
    public TimeSpan NextTopUp;

    float IKsMinigameModifierScaled.ModifierValue { get => Value; set => Value = value; }
}

[RegisterComponent]
public sealed partial class KsModifierXrayComponent : Component;
