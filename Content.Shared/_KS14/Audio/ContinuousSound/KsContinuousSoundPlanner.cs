using Content.Shared._KS14.Random.Helpers;

namespace Content.Shared._KS14.Audio.ContinuousSound;

/// <summary>
///     Where one continuous sound is in its sequence on a client.
/// </summary>
public enum KsContinuousSoundPhase : byte
{
    /// <summary>
    ///     Nothing playing and nothing due.
    /// </summary>
    None,

    /// <summary>
    ///     On; the start clip is playing and the loop is due at <see cref="KsContinuousSoundPlayback.NextAt"/>.
    /// </summary>
    Start,

    /// <summary>
    ///     On; the loop is playing.
    /// </summary>
    Loop,

    /// <summary>
    ///     On, with nothing left to play: a sound with no loop whose start clip has finished.
    /// </summary>
    Idle,

    /// <summary>
    ///     Off; the start clip is playing out and the end clip is due at <see cref="KsContinuousSoundPlayback.NextAt"/>
    ///         (<see cref="KsContinuousSoundStopDuringStart.Finish"/>).
    /// </summary>
    Finishing,

    /// <summary>
    ///     Off; the end clip is playing until <see cref="KsContinuousSoundPlayback.NextAt"/>.
    /// </summary>
    End,
}

/// <summary>
///     What a client must do to one sound's clips, in this order: stops and fades, then plays.
/// </summary>
[Flags]
public enum KsContinuousSoundActions : ushort
{
    None = 0,
    StopStart = 1 << 0,
    StopLoop = 1 << 1,
    StopEnd = 1 << 2,

    /// <summary>
    ///     Fade the start clip out from <see cref="KsContinuousSoundPlan.FadeOutFrom"/>, then stop it.
    /// </summary>
    FadeStart = 1 << 3,

    /// <summary>
    ///     Fade the loop out from <see cref="KsContinuousSoundPlan.FadeOutFrom"/>, then stop it.
    /// </summary>
    FadeLoop = 1 << 4,

    PlayStart = 1 << 5,
    PlayLoop = 1 << 6,
    PlayEnd = 1 << 7,

    Stop = StopStart | StopLoop | StopEnd,
}

/// <summary>
///     One sound's playback on a client, as the planner left it.
/// </summary>
public record struct KsContinuousSoundPlayback
{
    public KsContinuousSoundPhase Phase;

    /// <summary>
    ///     When the sound turned on, as the networked state says: what a later state is compared to.
    /// </summary>
    public TimeSpan ServerSince;

    /// <summary>
    ///     When the sequence being played began: <see cref="ServerSince"/>, or later if the change was heard of
    ///         within <see cref="KsContinuousSoundTimings.FreshWindow"/> and so played from the top.
    /// </summary>
    public TimeSpan PlaySince;

    /// <summary>
    ///     When the end of the sequence being played began, the same way.
    /// </summary>
    public TimeSpan PlayStoppedAt;

    /// <summary>
    ///     When the planner next has something to do for this sound, if ever.
    /// </summary>
    public TimeSpan? NextAt;
}

/// <summary>
///     What the planner works from: a <see cref="KsContinuousSoundPrototype"/>'s settings with the lengths of the clips
///         a client picked. A null length is a clip the sound doesn't have.
/// </summary>
public readonly record struct KsContinuousSoundTimings(
    TimeSpan? Start,
    TimeSpan? Loop,
    TimeSpan? End,
    TimeSpan LoopLead = default,
    KsContinuousSoundStopDuringStart StopDuringStart = KsContinuousSoundStopDuringStart.Cut,
    bool EndCutsLoop = true,
    TimeSpan FadeIn = default,
    TimeSpan FadeOut = default,
    TimeSpan FreshWindow = default)
{
    public static KsContinuousSoundTimings FromPrototype(KsContinuousSoundPrototype prototype,
        TimeSpan? start,
        TimeSpan? loop,
        TimeSpan? end)
    {
        return new KsContinuousSoundTimings(start,
            loop,
            end,
            prototype.LoopLead,
            prototype.StopDuringStart,
            prototype.EndCutsLoop,
            prototype.FadeIn,
            prototype.FadeOut,
            prototype.FreshWindow);
    }
}

/// <summary>
///     The result of one <see cref="KsContinuousSoundPlanner.Plan"/>: what to stop, fade and play, and from where.
/// </summary>
public record struct KsContinuousSoundPlan
{
    public KsContinuousSoundActions Actions;
    public TimeSpan StartOffset;
    public TimeSpan LoopOffset;
    public TimeSpan EndOffset;

    /// <summary>
    ///     When a fade-out asked for by <see cref="KsContinuousSoundActions.FadeStart"/> or
    ///         <see cref="KsContinuousSoundActions.FadeLoop"/> begins.
    /// </summary>
    public TimeSpan FadeOutFrom;

    public readonly bool Has(KsContinuousSoundActions action)
    {
        return (Actions & action) != 0;
    }
}

/// <summary>
///     Turns a continuous sound's networked state and a client's playback of it into what to play now. Pure: no
///         entities, no audio, the same answer for the same inputs, so every case is testable without a client.
/// </summary>
public static class KsContinuousSoundPlanner
{
    /// <summary>
    ///     Brings one sound's playback up to date.
    /// </summary>
    /// <param name="timings">The sound's settings and clip lengths.</param>
    /// <param name="activeSince">When the sound turned on, or null if it is off.</param>
    /// <param name="stoppedAt">When it last turned off, if that is still recorded.</param>
    /// <param name="playback">What this client is playing for it; updated in place.</param>
    /// <param name="now">The client's current time.</param>
    /// <param name="tolerance">How far apart two start times may be and still be the same start (prediction).</param>
    public static KsContinuousSoundPlan Plan(in KsContinuousSoundTimings timings,
        TimeSpan? activeSince,
        TimeSpan? stoppedAt,
        ref KsContinuousSoundPlayback playback,
        TimeSpan now,
        TimeSpan tolerance)
    {
        var plan = new KsContinuousSoundPlan();
        var playingOn = playback.Phase is KsContinuousSoundPhase.Start
            or KsContinuousSoundPhase.Loop
            or KsContinuousSoundPhase.Idle;

        if (activeSince is { } since)
        {
            if (playingOn && (playback.ServerSince - since).Duration() <= tolerance)
            {
                Advance(timings, ref plan, ref playback, now);
                return plan;
            }

            // Not playing this start: stop whatever is left of an earlier one and join this.
            if (playback.Phase != KsContinuousSoundPhase.None)
                plan.Actions |= KsContinuousSoundActions.Stop;

            Join(timings, since, ref plan, ref playback, now);
            return plan;
        }

        if (playingOn)
        {
            StopPlaying(timings, stoppedAt, ref plan, ref playback, now);
            return plan;
        }

        // Off, and either nothing is playing (so an old stop is never heard), or an ending is under way.
        Advance(timings, ref plan, ref playback, now);
        return plan;
    }

    /// <summary>
    ///     The loop's gain while it fades in (a sound with no start clip), from 0 to 1.
    /// </summary>
    public static float LoopFadeInGain(in KsContinuousSoundTimings timings, in KsContinuousSoundPlayback playback, TimeSpan now)
    {
        if (timings.Start != null || timings.FadeIn <= TimeSpan.Zero)
            return 1f;

        return Math.Clamp((float)((now - playback.PlaySince) / timings.FadeIn), 0f, 1f);
    }

    /// <summary>
    ///     Whether the loop is still fading in, so its gain needs driving.
    /// </summary>
    public static bool IsLoopFadingIn(in KsContinuousSoundTimings timings, in KsContinuousSoundPlayback playback, TimeSpan now)
    {
        return playback.Phase == KsContinuousSoundPhase.Loop
            && timings.Start == null
            && timings.FadeIn > TimeSpan.Zero
            && now < playback.PlaySince + timings.FadeIn;
    }

    /// <summary>
    ///     A fading-out clip's gain, from 1 to 0.
    /// </summary>
    public static float FadeOutGain(TimeSpan fadeOut, TimeSpan fadeOutFrom, TimeSpan now)
    {
        if (fadeOut <= TimeSpan.Zero)
            return 0f;

        return Math.Clamp(1f - (float)((now - fadeOutFrom) / fadeOut), 0f, 1f);
    }

    /// <summary>
    ///     Which file of a collection a clip plays. Every client picks the same one for the same emitter, start (or
    ///         stop) time, sound and clip, so the pick survives the planner running again.
    /// </summary>
    /// <param name="count">How many files the collection has.</param>
    /// <param name="emitterNetId">The emitter's <see cref="NetEntity"/> id.</param>
    /// <param name="epoch">When the sound turned on (start and loop clips) or off (end clip), as the server says.</param>
    /// <param name="soundId">The sound's prototype id.</param>
    /// <param name="clip">Which clip: tells the start, loop and end picks apart.</param>
    public static int PickIndex(int count, int emitterNetId, TimeSpan epoch, string soundId, int clip)
    {
        if (count <= 1)
            return 0;

        var random = KsSharedRandomExtensions.RandomWithHashCodeCombinedSeed(emitterNetId,
            (int)(epoch.Ticks / TimeSpan.TicksPerMillisecond),
            StableHash(soundId),
            clip);

        return random.Next(count);
    }

    /// <summary>
    ///     A string hash that is the same in every process, unlike <see cref="string.GetHashCode()"/>.
    /// </summary>
    private static int StableHash(string value)
    {
        var hash = unchecked((int)2166136261);
        foreach (var character in value)
            hash = unchecked((hash ^ character) * 16777619);

        return hash;
    }

    /// <summary>
    ///     Starts playing a sound that turned on at <paramref name="since"/>, part way through if that was a while ago.
    /// </summary>
    private static void Join(in KsContinuousSoundTimings timings,
        TimeSpan since,
        ref KsContinuousSoundPlan plan,
        ref KsContinuousSoundPlayback playback,
        TimeSpan now)
    {
        // Heard of soon enough (network latency, or a prediction): play from the top, a little late, rather than
        //      clip the attack. Long ago: join where everyone else is.
        var playSince = now - since < timings.FreshWindow ? now : since;

        playback = new KsContinuousSoundPlayback
        {
            ServerSince = since,
            PlaySince = playSince,
            NextAt = null,
        };

        var elapsed = now - playSince;
        if (timings.Start is { } startLength)
        {
            var handoff = LoopHandoff(timings, playSince, startLength);
            if (now < handoff)
            {
                plan.Actions |= KsContinuousSoundActions.PlayStart;
                plan.StartOffset = elapsed;
                playback.Phase = KsContinuousSoundPhase.Start;
                playback.NextAt = handoff;
                return;
            }

            if (timings.Loop is { } loopLength)
            {
                plan.Actions |= KsContinuousSoundActions.PlayLoop;
                plan.LoopOffset = Modulo(now - handoff, loopLength);
                playback.Phase = KsContinuousSoundPhase.Loop;
                return;
            }

            playback.Phase = KsContinuousSoundPhase.Idle;
            return;
        }

        if (timings.Loop is { } loopOnlyLength)
        {
            plan.Actions |= KsContinuousSoundActions.PlayLoop;
            plan.LoopOffset = Modulo(elapsed, loopOnlyLength);
            playback.Phase = KsContinuousSoundPhase.Loop;
            return;
        }

        // Only an end clip: nothing to hear until it stops.
        playback.Phase = KsContinuousSoundPhase.Idle;
    }

    /// <summary>
    ///     Moves a sequence on when its next step falls due.
    /// </summary>
    private static void Advance(in KsContinuousSoundTimings timings,
        ref KsContinuousSoundPlan plan,
        ref KsContinuousSoundPlayback playback,
        TimeSpan now)
    {
        if (playback.NextAt is not { } nextAt || now < nextAt)
            return;

        switch (playback.Phase)
        {
            case KsContinuousSoundPhase.Start:
                // The start clip rings out on its own and despawns itself; it overlaps the loop by the lead.
                if (timings.Loop is { } loopLength)
                {
                    plan.Actions |= KsContinuousSoundActions.PlayLoop;
                    plan.LoopOffset = Modulo(now - nextAt, loopLength);
                    playback.Phase = KsContinuousSoundPhase.Loop;
                }
                else
                {
                    playback.Phase = KsContinuousSoundPhase.Idle;
                }

                playback.NextAt = null;
                break;

            case KsContinuousSoundPhase.Finishing:
                if (timings.End is { } endLength && now - nextAt < endLength)
                {
                    plan.Actions |= KsContinuousSoundActions.PlayEnd;
                    plan.EndOffset = now - nextAt;
                    playback.Phase = KsContinuousSoundPhase.End;
                    playback.PlayStoppedAt = nextAt;
                    playback.NextAt = nextAt + endLength;
                }
                else
                {
                    playback = default;
                }

                break;

            case KsContinuousSoundPhase.End:
                playback = default;
                break;

            default:
                playback.NextAt = null;
                break;
        }
    }

    /// <summary>
    ///     Stops a sound that was playing its start or loop.
    /// </summary>
    private static void StopPlaying(in KsContinuousSoundTimings timings,
        TimeSpan? stoppedAt,
        ref KsContinuousSoundPlan plan,
        ref KsContinuousSoundPlayback playback,
        TimeSpan now)
    {
        // A stop with no record, or one too old to still be ending, is silent: a prediction the server refused,
        //      or a change heard of long after.
        TimeSpan? endFrom = null;
        if (stoppedAt is { } stopped && timings.End is { } endLength)
        {
            var sinceStop = now - stopped;
            if (sinceStop < timings.FreshWindow)
                endFrom = now;
            else if (sinceStop < endLength)
                endFrom = stopped;
        }

        if (endFrom is not { } endStart)
        {
            if (stoppedAt != null
                && timings.StopDuringStart == KsContinuousSoundStopDuringStart.Finish
                && playback.Phase == KsContinuousSoundPhase.Start
                && timings.Start is { } startLength
                && now - stoppedAt.Value < timings.FreshWindow)
            {
                // Finish with no end clip: the start plays out, the loop never comes.
                playback.Phase = KsContinuousSoundPhase.Finishing;
                playback.NextAt = playback.PlaySince + startLength;
                return;
            }

            FadeOrStop(timings, ref plan, now, KsContinuousSoundActions.StopStart | KsContinuousSoundActions.StopLoop);
            playback = default;
            return;
        }

        var end = timings.End!.Value;
        if (playback.Phase == KsContinuousSoundPhase.Start
            && timings.StopDuringStart == KsContinuousSoundStopDuringStart.Finish
            && timings.Start is { } finishLength)
        {
            var finishAt = playback.PlaySince + finishLength;
            if (now < finishAt)
            {
                playback.Phase = KsContinuousSoundPhase.Finishing;
                playback.NextAt = finishAt;
                return;
            }

            endStart = finishAt;
        }

        plan.Actions |= KsContinuousSoundActions.StopStart;
        if (timings.EndCutsLoop)
            plan.Actions |= KsContinuousSoundActions.StopLoop;
        else
            FadeOrStop(timings, ref plan, now, KsContinuousSoundActions.StopLoop);

        if (now - endStart >= end)
        {
            playback = default;
            return;
        }

        plan.Actions |= KsContinuousSoundActions.PlayEnd;
        plan.EndOffset = now - endStart;
        playback.Phase = KsContinuousSoundPhase.End;
        playback.PlayStoppedAt = endStart;
        playback.NextAt = endStart + end;
    }

    /// <summary>
    ///     Fades the given clips out over <see cref="KsContinuousSoundTimings.FadeOut"/>, or stops them if there is none.
    /// </summary>
    private static void FadeOrStop(in KsContinuousSoundTimings timings,
        ref KsContinuousSoundPlan plan,
        TimeSpan now,
        KsContinuousSoundActions stops)
    {
        if (timings.FadeOut <= TimeSpan.Zero)
        {
            plan.Actions |= stops;
            return;
        }

        if ((stops & KsContinuousSoundActions.StopStart) != 0)
            plan.Actions |= KsContinuousSoundActions.FadeStart;

        if ((stops & KsContinuousSoundActions.StopLoop) != 0)
            plan.Actions |= KsContinuousSoundActions.FadeLoop;

        plan.FadeOutFrom = now;
    }

    private static TimeSpan LoopHandoff(in KsContinuousSoundTimings timings, TimeSpan playSince, TimeSpan startLength)
    {
        if (timings.Loop == null)
            return playSince + startLength;

        var lead = timings.LoopLead > startLength ? startLength : timings.LoopLead;
        return playSince + startLength - lead;
    }

    private static TimeSpan Modulo(TimeSpan value, TimeSpan length)
    {
        if (length <= TimeSpan.Zero)
            return TimeSpan.Zero;

        return TimeSpan.FromTicks(value.Ticks % length.Ticks);
    }
}
