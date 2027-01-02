using System.Numerics;
using Content.Client._KS14.Audio;
using Content.Client._KS14.Hallucinations;
using Content.Client._KS14.Sprite;
using Content.Client.Examine;
using Content.Shared._KS14.CloneLocalVisuals;
using Content.Shared._KS14.Examine;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Examine;

/// <summary>
///     Plays <see cref="KsExamineReactionComponent"/> when this client examines something that has it.
/// </summary>
public sealed partial class KsExamineReactionSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private KsFigureHallucinationSystem _figureSystem = default!;
    [Dependency] private KsSpriteFrameOffsetSystem _frameOffsetSystem = default!;
    [Dependency] private KsUnrecordedAudioSystem _unrecordedAudioSystem = default!;
    [Dependency] private EntityQuery<CloneLocalVisualsComponent> _cloneVisualsQuery = default!;

    public override void Initialize()
    {
        base.Initialize();
        UpdatesBefore.Add(typeof(KsSpriteFrameOffsetApplySystem));
    }

    [SubscribeLocalEvent]
    private void OnClientExamined(Entity<KsExamineReactionComponent> entity, ref ClientExaminedEvent args)
    {
        // Still reacting, or did too recently.
        if (HasComp<KsExamineReactionPlaybackComponent>(entity))
            return;

        var playbackComponent = AddComp<KsExamineReactionPlaybackComponent>(entity);
        playbackComponent.StartTime = _gameTiming.CurTime;
        PutOnDisplacement(entity, playbackComponent);

        if (entity.Comp.Sound is { } sound)
            _unrecordedAudioSystem.PlayStatic(sound, Transform(entity).Coordinates);
    }

    [SubscribeLocalEvent]
    private void OnReactionShutdown(Entity<KsExamineReactionComponent> entity, ref ComponentShutdown args)
    {
        RemComp<KsExamineReactionPlaybackComponent>(entity);
    }

    [SubscribeLocalEvent]
    private void OnPlaybackShutdown(Entity<KsExamineReactionPlaybackComponent> entity, ref ComponentShutdown args)
    {
        Settle(entity);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var query = EntityQueryEnumerator<KsExamineReactionPlaybackComponent, KsExamineReactionComponent>();
        while (query.MoveNext(out var uid, out var playbackComponent, out var reactionComponent))
        {
            if (playbackComponent.LifeStage > ComponentLifeStage.Running)
                continue;

            var elapsed = _gameTiming.CurTime - playbackComponent.StartTime;
            if (elapsed < reactionComponent.Duration)
                Shake((uid, playbackComponent, reactionComponent), elapsed);
            else
                Settle((uid, playbackComponent));

            var vanishing = reactionComponent.VanishAfter != null && IsClientSide(uid);
            if (vanishing)
            {
                // It stays in playback until it is gone, and asking again while it fades does nothing.
                if (elapsed >= reactionComponent.VanishAfter)
                    _figureSystem.Vanish(uid);

                continue;
            }

            if (elapsed >= reactionComponent.Duration && elapsed >= reactionComponent.Cooldown)
                RemCompDeferred(uid, playbackComponent);
        }
    }

    private void Shake(Entity<KsExamineReactionPlaybackComponent, KsExamineReactionComponent> entity, TimeSpan elapsed)
    {
        var (uid, playbackComponent, reactionComponent) = entity;
        if (reactionComponent.Shake == 0f || _gameTiming.CurTime < playbackComponent.NextShakeTime)
            return;

        playbackComponent.NextShakeTime = _gameTiming.CurTime + reactionComponent.ShakeInterval;

        // A direction at random but the full distance, or some throws would barely show.
        var reach = reactionComponent.Shake * (1f - (float)(elapsed / reactionComponent.Duration));
        _frameOffsetSystem.SetContribution(uid, KsSpriteFrameOffset.ExamineReaction, _random.NextAngle().ToVec() * reach);
    }

    private void PutOnDisplacement(Entity<KsExamineReactionComponent> entity, KsExamineReactionPlaybackComponent playbackComponent)
    {
        if (entity.Comp.Displacement is not { } displacement || !_cloneVisualsQuery.TryComp(entity, out var cloneVisualsComponent))
            return;

        playbackComponent.UsualDisplacement = cloneVisualsComponent.Displacement;
        playbackComponent.Displaced = true;
        cloneVisualsComponent.Displacement = displacement;
    }

    /// <summary>
    ///     Puts the sprite back as it was before the reaction. Nothing happens if it already is.
    /// </summary>
    private void Settle(Entity<KsExamineReactionPlaybackComponent> entity)
    {
        _frameOffsetSystem.SetContribution(entity, KsSpriteFrameOffset.ExamineReaction, Vector2.Zero);

        if (!entity.Comp.Displaced)
            return;

        entity.Comp.Displaced = false;
        if (_cloneVisualsQuery.TryComp(entity, out var cloneVisualsComponent))
            cloneVisualsComponent.Displacement = entity.Comp.UsualDisplacement;
    }
}
