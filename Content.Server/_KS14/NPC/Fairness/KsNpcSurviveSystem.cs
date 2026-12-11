using Content.Server._KS14.NPC.Recovery;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     Breaking off, hurt: an NPC with <see cref="KsNpcFairnessComponent.Survive"/> whose damage reaches
///         <see cref="KsNpcSurviveSettings.BreakOffFraction"/> of its critical threshold gets to cover and holds there for a time
///         drawn between <see cref="KsNpcSurviveSettings.MinHoldTime"/> and <see cref="KsNpcSurviveSettings.MaxHoldTime"/>, then
///         fights again, at the same health. It may break off again only <see cref="KsNpcSurviveSettings.RearmTime"/> after the
///         hold, and a search that found no cover is not repeated for <see cref="KsNpcSurviveSettings.CoverSearchRetryTime"/>.
///     <para>
///         The hold is <see cref="NpcRecoverySystem"/>'s wait for meds, with no meds (<see cref="NpcRecoverySystem.StartHold"/>),
///             so the HTN branches that keep a recovering NPC in place keep this one there too. HTN asks
///             <see cref="IsBreakOffDue"/> (<c>BreakOffDuePrecondition</c>), gets to cover, and starts the hold
///             (<c>StartBreakOffOperator</c>). An NPC without the settings never breaks off.
///     </para>
/// </summary>
public sealed partial class KsNpcSurviveSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IRobustRandom _robustRandom = default!;
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private MobThresholdSystem _mobThresholdSystem = default!;
    [Dependency] private NpcRecoverySystem _npcRecoverySystem = default!;

    [Dependency] private EntityQuery<DamageableComponent> _damageableQuery = default!;
    [Dependency] private EntityQuery<KsNpcFairnessComponent> _fairnessQuery = default!;

    /// <summary>
    ///     Whether <paramref name="uid"/> is hurt enough to break off, and may: it has the settings, is not already holding or
    ///         waiting for meds, and its last hold was long enough ago. Pure.
    /// </summary>
    public bool IsBreakOffDue(EntityUid uid)
    {
        if (!_fairnessQuery.TryComp(uid, out var fairnessComponent) ||
            fairnessComponent.Survive is not { } settings ||
            _gameTiming.CurTime < fairnessComponent.BreakOffReadyAt ||
            _gameTiming.CurTime < fairnessComponent.BreakOffSearchReadyAt ||
            _npcRecoverySystem.IsRecovering(uid))
        {
            return false;
        }

        return TryGetHurtFraction(uid, out var hurtFraction) && hurtFraction >= settings.BreakOffFraction;
    }

    /// <summary>
    ///     Starts <paramref name="uid"/>'s hold in cover, if a break-off is still due, and sets when it may break off again.
    /// </summary>
    public void StartBreakOff(EntityUid uid)
    {
        if (!IsBreakOffDue(uid) ||
            !_fairnessQuery.TryComp(uid, out var fairnessComponent) ||
            fairnessComponent.Survive is not { } settings)
        {
            return;
        }

        var holdTime = StartHold(uid, settings.MinHoldTime, settings.MaxHoldTime);
        fairnessComponent.BreakOffReadyAt = _gameTiming.CurTime + holdTime + settings.RearmTime;
    }

    /// <summary>
    ///     Records that <paramref name="uid"/>'s search for cover to break off to found none: it is not due to break off again
    ///         for <see cref="KsNpcSurviveSettings.CoverSearchRetryTime"/>.
    /// </summary>
    public void StartCoverSearchBackoff(EntityUid uid)
    {
        if (_fairnessQuery.TryComp(uid, out var fairnessComponent) &&
            fairnessComponent.Survive is { } settings)
        {
            fairnessComponent.BreakOffSearchReadyAt = _gameTiming.CurTime + settings.CoverSearchRetryTime;
        }
    }

    /// <summary>
    ///     Starts a hold in place (<see cref="NpcRecoverySystem.StartHold"/>) for a time drawn between
    ///         <paramref name="minHoldTime"/> and <paramref name="maxHoldTime"/>, and returns that time.
    /// </summary>
    public TimeSpan StartHold(EntityUid uid, TimeSpan minHoldTime, TimeSpan maxHoldTime)
    {
        var holdTime = maxHoldTime > minHoldTime
            ? _robustRandom.Next(minHoldTime, maxHoldTime)
            : minHoldTime;

        _npcRecoverySystem.StartHold(uid, holdTime);
        return holdTime;
    }

    /// <summary>
    ///     How far <paramref name="uid"/> looks for cover to break off to, if its settings say.
    /// </summary>
    public float? GetCoverRange(EntityUid uid)
    {
        return _fairnessQuery.TryComp(uid, out var fairnessComponent) ? fairnessComponent.Survive?.CoverRange : null;
    }

    /// <summary>
    ///     Its damage as a share of its critical threshold. False for one with no damage or no critical threshold.
    /// </summary>
    private bool TryGetHurtFraction(EntityUid uid, out float hurtFraction)
    {
        hurtFraction = 0f;

        if (!_damageableQuery.TryComp(uid, out var damageableComponent) ||
            !_mobThresholdSystem.TryGetThresholdForState(uid, MobState.Critical, out var criticalThreshold) ||
            criticalThreshold.Value <= FixedPoint2.Zero)
        {
            return false;
        }

        hurtFraction = (float) (_damageableSystem.GetTotalDamage((uid, damageableComponent)) / criticalThreshold.Value);
        return true;
    }
}
