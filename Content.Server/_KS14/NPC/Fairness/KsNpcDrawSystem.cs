using Content.Server._KS14.NPC.HTN.Preconditions;
using Content.Server._KS14.NPC.Lights;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Voices;
using Content.Server.Chat.Systems;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     The draw: an NPC with <see cref="KsNpcFairnessComponent"/> that sees a new target shouts, raises its weapon and
///         only then fires (<see cref="KsNpcDrawSettings"/>). Longer when it was not already fighting, when the target was
///         behind it, or in the dark; shorter for a switch between targets mid-fight. Ranged NPC combat tells it of every
///         tick it has its target in sight (<see cref="NoteSight"/>) and asks it before each shot (<see cref="IsDrawn"/>),
///         so the beat runs while the NPC turns to face the target and finishes aiming.
///     <para>
///         Not for a light it shoots out, nor for suppressive fire at a spot, which goes its own way.
///     </para>
/// </summary>
public sealed partial class KsNpcDrawSystem : EntitySystem
{
    [Dependency] private ChatSystem _chatSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private NpcLightShooterSystem _npcLightShooterSystem = default!;
    [Dependency] private NpcPerceptionSystem _npcPerceptionSystem = default!;
    [Dependency] private NpcVoiceSystem _npcVoiceSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<KsNpcFairnessComponent> _fairnessQuery = default!;
    [Dependency] private EntityQuery<HTNComponent> _htnQuery = default!;
    [Dependency] private EntityQuery<NpcPerceptionComponent> _perceptionQuery = default!;

    /// <summary>
    ///     <paramref name="uid"/> has <paramref name="targetUid"/> in sight this tick: starts a draw on it if it is a new
    ///         target, or one out of sight for longer than <see cref="KsNpcDrawSettings.ForgetTime"/>.
    /// </summary>
    public void NoteSight(EntityUid uid, EntityUid targetUid)
    {
        if (!_fairnessQuery.TryComp(uid, out var fairnessComponent) || _npcLightShooterSystem.IsLight(targetUid))
            return;

        var now = _gameTiming.CurTime;
        if (fairnessComponent.DrawTarget != targetUid || now - fairnessComponent.LastSeenAt > fairnessComponent.Draw.ForgetTime)
            StartDraw((uid, fairnessComponent), targetUid, now);

        fairnessComponent.LastSeenAt = now;
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> may fire at <paramref name="targetUid"/>: always, without
    ///         <see cref="KsNpcFairnessComponent"/>, or at a light.
    /// </summary>
    public bool IsDrawn(EntityUid uid, EntityUid targetUid)
    {
        if (!_fairnessQuery.TryComp(uid, out var fairnessComponent) || _npcLightShooterSystem.IsLight(targetUid))
            return true;

        return fairnessComponent.DrawTarget == targetUid && _gameTiming.CurTime >= fairnessComponent.DrawReadyAt;
    }

    private void StartDraw(Entity<KsNpcFairnessComponent> entity, EntityUid targetUid, TimeSpan now)
    {
        var settings = entity.Comp.Draw;

        // Firing at another target it still had in sight a moment ago: only a switch of aim.
        var retarget = entity.Comp.DrawTarget is { } previousUid &&
            previousUid != targetUid &&
            entity.Comp.DrawReadyAt <= entity.Comp.LastSeenAt &&
            now - entity.Comp.LastSeenAt <= settings.ForgetTime;

        var factor = retarget ? settings.RetargetFactor : GetFirstSightFactor(entity, targetUid, now);

        entity.Comp.DrawTarget = targetUid;
        entity.Comp.DrawReadyAt = now + settings.Time * factor;

        Shout(entity, now);
    }

    /// <summary>
    ///     The product of every factor that applies to a first sight of <paramref name="targetUid"/>, capped.
    /// </summary>
    private float GetFirstSightFactor(Entity<KsNpcFairnessComponent> entity, EntityUid targetUid, TimeSpan now)
    {
        var settings = entity.Comp.Draw;
        var factor = 1f;

        if (!IsAlert(entity, now))
            factor *= settings.SurpriseFactor;

        if (IsBehind(entity.Owner, targetUid, settings.BehindAngle))
            factor *= settings.BehindFactor;

        if (IsDark(entity.Owner, targetUid))
            factor *= settings.DarkFactor;

        return MathF.Min(settings.MaxFactor, factor);
    }

    private bool IsAlert(Entity<KsNpcFairnessComponent> entity, TimeSpan now)
    {
        if (entity.Comp.DrawTarget != null && now - entity.Comp.LastSeenAt <= entity.Comp.Draw.SurpriseWindow)
            return true;

        return entity.Comp.Draw.AlertMarker is { } alertMarker &&
            _htnQuery.TryComp(entity.Owner, out var htnComponent) &&
            HasVirtualMarkerPrecondition.HasMarker(htnComponent.Blackboard, alertMarker, EntityManager);
    }

    private bool IsBehind(EntityUid uid, EntityUid targetUid, Angle behindAngle)
    {
        var (worldPosition, facing) = _transformSystem.GetWorldPositionRotation(uid);
        var bearing = (_transformSystem.GetWorldPosition(targetUid) - worldPosition).ToWorldAngle();
        return Math.Abs(Angle.ShortestDistance(facing, bearing).Theta) > behindAngle.Theta;
    }

    /// <summary>
    ///     Whether <paramref name="targetUid"/> looks too dark to <paramref name="uid"/> to aim at properly, by its
    ///         perception's own measure. NaN, for a light level not known, is not dark.
    /// </summary>
    private bool IsDark(EntityUid uid, EntityUid targetUid)
    {
        if (!_perceptionQuery.TryComp(uid, out var perceptionComponent) || perceptionComponent.DarkAimLightLevel <= 0f)
            return false;

        return _npcPerceptionSystem.GetSeenLight((uid, perceptionComponent), targetUid) < perceptionComponent.DarkAimLightLevel;
    }

    /// <summary>
    ///     The weapon coming up, and a word: its voice set's <c>Contact</c> callout, in chat, unless it has just said its
    ///         HTN's own contact line (<see cref="KsNpcDrawSettings.SharedLineCooldownKey"/>).
    /// </summary>
    private void Shout(Entity<KsNpcFairnessComponent> entity, TimeSpan now)
    {
        var settings = entity.Comp.Draw;

        if (settings.Sound != null)
            _audioSystem.PlayPvs(settings.Sound, entity.Owner);

        if (settings.Emote is { } emote)
            _chatSystem.TryEmoteWithoutChat(entity.Owner, emote.Id, networkedFilter: Filter.Pvs(entity.Owner));

        NPCBlackboard? blackboard = null;
        if (settings.SharedLineCooldownKey is { } lineKey && _htnQuery.TryComp(entity.Owner, out var htnComponent))
        {
            blackboard = htnComponent.Blackboard;
            if (blackboard.TryGetValue<TimeSpan>(lineKey, out var lineHeldUntil, EntityManager) && now < lineHeldUntil)
                return;
        }

        if (!_npcVoiceSystem.TrySpeakCallout(entity.Owner, NpcCallout.Contact, settings.ShoutCooldown))
            return;

        if (blackboard != null && settings.SharedLineCooldownKey is { } sharedKey)
            blackboard.SetValue(sharedKey, now + settings.ShoutCooldown);
    }
}
