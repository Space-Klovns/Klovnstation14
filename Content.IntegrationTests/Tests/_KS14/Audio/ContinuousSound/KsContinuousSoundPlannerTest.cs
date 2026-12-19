#nullable enable
using System.Collections.Generic;
using Content.Shared._KS14.Audio.ContinuousSound;

namespace Content.IntegrationTests.Tests._KS14.Audio.ContinuousSound;

/// <summary>
///     The continuous-sound planner on its own: plain cases, no server or client.
/// </summary>
[TestFixture]
[TestOf(typeof(KsContinuousSoundPlanner))]
public sealed class KsContinuousSoundPlannerTest
{
    private static readonly TimeSpan StartLength = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LoopLength = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan EndLength = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan Lead = TimeSpan.FromSeconds(0.1);
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(0.05);

    private static readonly KsContinuousSoundTimings Full = new(StartLength, LoopLength, EndLength,
        LoopLead: Lead,
        FreshWindow: Fresh);

    private static TimeSpan Seconds(double seconds) => TimeSpan.FromSeconds(seconds);

    /// <summary>
    ///     Plays a sound on from <paramref name="since"/> as if first heard of at <paramref name="now"/>.
    /// </summary>
    private static KsContinuousSoundPlan Join(in KsContinuousSoundTimings timings,
        TimeSpan since,
        TimeSpan now,
        out KsContinuousSoundPlayback playback)
    {
        playback = default;
        return KsContinuousSoundPlanner.Plan(timings, since, null, ref playback, now, Tolerance);
    }

    [Test]
    public void TestAFreshStartPlaysTheStartClipFromTheTop()
    {
        // Heard of 0.2 s late, inside the fresh window.
        var plan = Join(Full, Seconds(10), Seconds(10.2), out var playback);

        Assert.That(plan.Actions, Is.EqualTo(KsContinuousSoundActions.PlayStart));
        Assert.That(plan.StartOffset, Is.EqualTo(TimeSpan.Zero), "a fresh start plays from the top, not clipped");
        Assert.That(playback.Phase, Is.EqualTo(KsContinuousSoundPhase.Start));
        Assert.That(playback.NextAt, Is.EqualTo(Seconds(10.2) + StartLength - Lead),
            "and the whole schedule moves with it, so the loop still follows the full start clip");
    }

    [Test]
    public void TestAnOldStartIsJoinedPartWay()
    {
        var plan = Join(Full, Seconds(10), Seconds(10.7), out var playback);

        Assert.That(plan.Actions, Is.EqualTo(KsContinuousSoundActions.PlayStart));
        Assert.That(plan.StartOffset, Is.EqualTo(Seconds(0.7)), "past the fresh window, the start clip is joined where it is");
        Assert.That(playback.NextAt, Is.EqualTo(Seconds(10) + StartLength - Lead));
    }

    [Test]
    public void TestAStartLongAgoJoinsTheLoopAtTheRightPlace()
    {
        // 0.9 s of start before the loop, then 3 whole loops and 0.6 s.
        var now = Seconds(10) + StartLength - Lead + LoopLength * 3 + Seconds(0.6);
        var plan = Join(Full, Seconds(10), now, out var playback);

        Assert.That(plan.Actions, Is.EqualTo(KsContinuousSoundActions.PlayLoop), "a late joiner never hears the start clip");
        Assert.That(plan.LoopOffset.TotalSeconds, Is.EqualTo(0.6).Within(1e-6), "and joins the loop modulo its length");
        Assert.That(playback.Phase, Is.EqualTo(KsContinuousSoundPhase.Loop));
        Assert.That(playback.NextAt, Is.Null);
    }

    [Test]
    public void TestTheSameStartWithinToleranceIsKept()
    {
        Join(Full, Seconds(10), Seconds(10), out var playback);

        // The server's state for a predicted start, a tick off.
        var plan = KsContinuousSoundPlanner.Plan(Full, Seconds(10.03), null, ref playback, Seconds(10.1), Tolerance);
        Assert.That(plan.Actions, Is.EqualTo(KsContinuousSoundActions.None), "a confirmed prediction doesn't restart the sound");
        Assert.That(playback.Phase, Is.EqualTo(KsContinuousSoundPhase.Start));
    }

    [Test]
    public void TestADifferentStartRestarts()
    {
        Join(Full, Seconds(10), Seconds(10), out var playback);

        var plan = KsContinuousSoundPlanner.Plan(Full, Seconds(10.3), null, ref playback, Seconds(10.4), Tolerance);
        Assert.That(plan.Has(KsContinuousSoundActions.StopStart), "turned off and on again between states: the old start stops");
        Assert.That(plan.Has(KsContinuousSoundActions.PlayStart), "and the new one plays");
        Assert.That(playback.ServerSince, Is.EqualTo(Seconds(10.3)));
    }

    [Test]
    public void TestTheLoopTakesOverWhenTheStartEnds()
    {
        Join(Full, Seconds(10), Seconds(10), out var playback);

        var early = KsContinuousSoundPlanner.Plan(Full, Seconds(10), null, ref playback, Seconds(10.5), Tolerance);
        Assert.That(early.Actions, Is.EqualTo(KsContinuousSoundActions.None), "nothing before the handoff");

        var handoffAt = Seconds(10) + StartLength - Lead;
        var plan = KsContinuousSoundPlanner.Plan(Full, Seconds(10), null, ref playback, handoffAt + Seconds(0.01), Tolerance);
        Assert.That(plan.Actions, Is.EqualTo(KsContinuousSoundActions.PlayLoop),
            "the loop starts and the start clip is left to ring out over the lead");
        Assert.That(plan.LoopOffset.TotalSeconds, Is.EqualTo(0.01).Within(1e-6), "a late frame joins the loop where it would be");
        Assert.That(playback.Phase, Is.EqualTo(KsContinuousSoundPhase.Loop));
    }

    [Test]
    public void TestAFreshStopCutsTheLoopAndPlaysTheEndFromTheTop()
    {
        var playback = LoopingSince(Seconds(10), Seconds(20));

        var plan = KsContinuousSoundPlanner.Plan(Full, null, Seconds(20), ref playback, Seconds(20.2), Tolerance);
        Assert.That(plan.Has(KsContinuousSoundActions.StopLoop | KsContinuousSoundActions.StopStart));
        Assert.That(plan.Has(KsContinuousSoundActions.PlayEnd));
        Assert.That(plan.EndOffset, Is.EqualTo(TimeSpan.Zero), "a fresh stop plays the end clip from the top");
        Assert.That(playback.Phase, Is.EqualTo(KsContinuousSoundPhase.End));
        Assert.That(playback.NextAt, Is.EqualTo(Seconds(20.2) + EndLength), "and the end is dropped when it finishes");

        var finished = KsContinuousSoundPlanner.Plan(Full, null, Seconds(20), ref playback, Seconds(20.2) + EndLength, Tolerance);
        Assert.That(finished.Actions, Is.EqualTo(KsContinuousSoundActions.None));
        Assert.That(playback.Phase, Is.EqualTo(KsContinuousSoundPhase.None));
    }

    [Test]
    public void TestAStopHeardOfLateJoinsTheEndPartWay()
    {
        var playback = LoopingSince(Seconds(10), Seconds(20));

        var plan = KsContinuousSoundPlanner.Plan(Full, null, Seconds(20), ref playback, Seconds(21), Tolerance);
        Assert.That(plan.Has(KsContinuousSoundActions.PlayEnd));
        Assert.That(plan.EndOffset, Is.EqualTo(Seconds(1)), "past the fresh window but inside the end clip: joined where it is");
    }

    [Test]
    public void TestAStopWithNoRecordIsSilent()
    {
        var playback = LoopingSince(Seconds(10), Seconds(20));

        var plan = KsContinuousSoundPlanner.Plan(Full, null, null, ref playback, Seconds(20), Tolerance);
        Assert.That(plan.Has(KsContinuousSoundActions.StopLoop), "a refused prediction stops the loop");
        Assert.That(plan.Has(KsContinuousSoundActions.PlayEnd), Is.False, "with no end clip: it never really started");
        Assert.That(playback.Phase, Is.EqualTo(KsContinuousSoundPhase.None));
    }

    [Test]
    public void TestAStopOlderThanTheEndClipIsSilent()
    {
        var playback = LoopingSince(Seconds(10), Seconds(30));

        var plan = KsContinuousSoundPlanner.Plan(Full, null, Seconds(20), ref playback, Seconds(30), Tolerance);
        Assert.That(plan.Has(KsContinuousSoundActions.StopLoop));
        Assert.That(plan.Has(KsContinuousSoundActions.PlayEnd), Is.False, "an ending already over is not played");
    }

    [Test]
    public void TestALateJoinerNeverHearsAnOldStop()
    {
        var playback = new KsContinuousSoundPlayback();

        var plan = KsContinuousSoundPlanner.Plan(Full, null, Seconds(20), ref playback, Seconds(20.1), Tolerance);
        Assert.That(plan.Actions, Is.EqualTo(KsContinuousSoundActions.None),
            "nothing was playing here, so there is nothing to end");
    }

    [Test]
    public void TestTurningOnAgainWhileEndingStopsTheEnd()
    {
        var playback = LoopingSince(Seconds(10), Seconds(20));
        KsContinuousSoundPlanner.Plan(Full, null, Seconds(20), ref playback, Seconds(20), Tolerance);
        Assert.That(playback.Phase, Is.EqualTo(KsContinuousSoundPhase.End));

        var plan = KsContinuousSoundPlanner.Plan(Full, Seconds(20.5), null, ref playback, Seconds(20.5), Tolerance);
        Assert.That(plan.Has(KsContinuousSoundActions.StopEnd), "the end clip stops");
        Assert.That(plan.Has(KsContinuousSoundActions.PlayStart), "and the sound starts over");
        Assert.That(playback.Phase, Is.EqualTo(KsContinuousSoundPhase.Start));
    }

    [Test]
    public void TestNoStartClipStartsTheLoopAtOnce()
    {
        var timings = Full with { Start = null };

        var plan = Join(timings, Seconds(10), Seconds(10.1), out var playback);
        Assert.That(plan.Actions, Is.EqualTo(KsContinuousSoundActions.PlayLoop));
        Assert.That(plan.LoopOffset, Is.EqualTo(TimeSpan.Zero));

        var late = Join(timings, Seconds(10), Seconds(10) + LoopLength * 2 + Seconds(0.75), out playback);
        Assert.That(late.Actions, Is.EqualTo(KsContinuousSoundActions.PlayLoop));
        Assert.That(late.LoopOffset.TotalSeconds, Is.EqualTo(0.75).Within(1e-6));
        Assert.That(playback.Phase, Is.EqualTo(KsContinuousSoundPhase.Loop));
    }

    [Test]
    public void TestNoLoopPlaysTheStartAloneThenTheEnd()
    {
        var timings = Full with { Loop = null };

        var plan = Join(timings, Seconds(10), Seconds(10), out var playback);
        Assert.That(plan.Actions, Is.EqualTo(KsContinuousSoundActions.PlayStart));
        Assert.That(playback.NextAt, Is.EqualTo(Seconds(10) + StartLength), "with no loop, the lead doesn't apply");

        var idle = KsContinuousSoundPlanner.Plan(timings, Seconds(10), null, ref playback, Seconds(12), Tolerance);
        Assert.That(idle.Actions, Is.EqualTo(KsContinuousSoundActions.None));
        Assert.That(playback.Phase, Is.EqualTo(KsContinuousSoundPhase.Idle), "on, with nothing left to play");

        var stop = KsContinuousSoundPlanner.Plan(timings, null, Seconds(13), ref playback, Seconds(13), Tolerance);
        Assert.That(stop.Has(KsContinuousSoundActions.PlayEnd), "turning off still plays the end clip");
    }

    [Test]
    public void TestNoEndClipJustStops()
    {
        var timings = Full with { End = null };
        var playback = LoopingSince(Seconds(10), Seconds(20), timings);

        var plan = KsContinuousSoundPlanner.Plan(timings, null, Seconds(20), ref playback, Seconds(20), Tolerance);
        Assert.That(plan.Actions, Is.EqualTo(KsContinuousSoundActions.StopStart | KsContinuousSoundActions.StopLoop));
        Assert.That(playback.Phase, Is.EqualTo(KsContinuousSoundPhase.None));
    }

    [Test]
    public void TestOnlyAnEndClip()
    {
        var timings = Full with { Start = null, Loop = null };

        var plan = Join(timings, Seconds(10), Seconds(10), out var playback);
        Assert.That(plan.Actions, Is.EqualTo(KsContinuousSoundActions.None), "nothing to hear while on");

        var stop = KsContinuousSoundPlanner.Plan(timings, null, Seconds(11), ref playback, Seconds(11), Tolerance);
        Assert.That(stop.Has(KsContinuousSoundActions.PlayEnd), "the end clip plays when it turns off");
    }

    [Test]
    public void TestFinishLetsTheStartPlayOutThenPlaysTheEnd()
    {
        var timings = Full with { StopDuringStart = KsContinuousSoundStopDuringStart.Finish };
        Join(timings, Seconds(10), Seconds(10), out var playback);

        var stop = KsContinuousSoundPlanner.Plan(timings, null, Seconds(10.3), ref playback, Seconds(10.3), Tolerance);
        Assert.That(stop.Actions, Is.EqualTo(KsContinuousSoundActions.None), "the start clip keeps playing");
        Assert.That(playback.Phase, Is.EqualTo(KsContinuousSoundPhase.Finishing));
        Assert.That(playback.NextAt, Is.EqualTo(Seconds(10) + StartLength), "until it ends, not until the loop would come in");

        var end = KsContinuousSoundPlanner.Plan(timings, null, Seconds(10.3), ref playback, Seconds(10) + StartLength, Tolerance);
        Assert.That(end.Actions, Is.EqualTo(KsContinuousSoundActions.PlayEnd), "then the end clip plays, and the loop never does");
        Assert.That(end.EndOffset, Is.EqualTo(TimeSpan.Zero));
        Assert.That(playback.Phase, Is.EqualTo(KsContinuousSoundPhase.End));
    }

    [Test]
    public void TestFinishWithNoEndClipLetsTheStartPlayOut()
    {
        var timings = Full with { End = null, StopDuringStart = KsContinuousSoundStopDuringStart.Finish };
        Join(timings, Seconds(10), Seconds(10), out var playback);

        var stop = KsContinuousSoundPlanner.Plan(timings, null, Seconds(10.3), ref playback, Seconds(10.3), Tolerance);
        Assert.That(stop.Actions, Is.EqualTo(KsContinuousSoundActions.None), "the start clip isn't cut");
        Assert.That(playback.Phase, Is.EqualTo(KsContinuousSoundPhase.Finishing));

        var done = KsContinuousSoundPlanner.Plan(timings, null, Seconds(10.3), ref playback, Seconds(10) + StartLength, Tolerance);
        Assert.That(done.Actions, Is.EqualTo(KsContinuousSoundActions.None), "and no loop follows it");
        Assert.That(playback.Phase, Is.EqualTo(KsContinuousSoundPhase.None));
    }

    [Test]
    public void TestCutStopsTheStartClip()
    {
        Join(Full, Seconds(10), Seconds(10), out var playback);

        var stop = KsContinuousSoundPlanner.Plan(Full, null, Seconds(10.3), ref playback, Seconds(10.3), Tolerance);
        Assert.That(stop.Has(KsContinuousSoundActions.StopStart), "cut: the start clip stops");
        Assert.That(stop.Has(KsContinuousSoundActions.PlayEnd), "and the end clip plays at once");
    }

    [Test]
    public void TestFadeOutWithNoEndClip()
    {
        var timings = Full with { End = null, FadeOut = Seconds(0.4) };
        var playback = LoopingSince(Seconds(10), Seconds(20), timings);

        var plan = KsContinuousSoundPlanner.Plan(timings, null, Seconds(20), ref playback, Seconds(20), Tolerance);
        Assert.That(plan.Actions, Is.EqualTo(KsContinuousSoundActions.FadeStart | KsContinuousSoundActions.FadeLoop),
            "with a fade-out the clips fade instead of stopping");
        Assert.That(plan.FadeOutFrom, Is.EqualTo(Seconds(20)));

        Assert.That(KsContinuousSoundPlanner.FadeOutGain(timings.FadeOut, Seconds(20), Seconds(20)), Is.EqualTo(1f));
        Assert.That(KsContinuousSoundPlanner.FadeOutGain(timings.FadeOut, Seconds(20), Seconds(20.2)), Is.EqualTo(0.5f).Within(1e-5f));
        Assert.That(KsContinuousSoundPlanner.FadeOutGain(timings.FadeOut, Seconds(20), Seconds(20.4)), Is.Zero);
    }

    [Test]
    public void TestTheLoopFadesUnderTheEndWhenTheEndDoesNotCutIt()
    {
        var timings = Full with { EndCutsLoop = false, FadeOut = Seconds(0.4) };
        var playback = LoopingSince(Seconds(10), Seconds(20), timings);

        var plan = KsContinuousSoundPlanner.Plan(timings, null, Seconds(20), ref playback, Seconds(20), Tolerance);
        Assert.That(plan.Has(KsContinuousSoundActions.FadeLoop), "the loop rings on, fading");
        Assert.That(plan.Has(KsContinuousSoundActions.StopLoop), Is.False);
        Assert.That(plan.Has(KsContinuousSoundActions.PlayEnd), "under the end clip");
    }

    [Test]
    public void TestTheLoopFadesInWithNoStartClip()
    {
        var timings = Full with { Start = null, FadeIn = Seconds(1) };
        Join(timings, Seconds(10), Seconds(10), out var playback);

        Assert.That(KsContinuousSoundPlanner.IsLoopFadingIn(timings, playback, Seconds(10.5)));
        Assert.That(KsContinuousSoundPlanner.LoopFadeInGain(timings, playback, Seconds(10.5)), Is.EqualTo(0.5f).Within(1e-5f));
        Assert.That(KsContinuousSoundPlanner.IsLoopFadingIn(timings, playback, Seconds(11)), Is.False);
        Assert.That(KsContinuousSoundPlanner.LoopFadeInGain(timings, playback, Seconds(11)), Is.EqualTo(1f));

        var withStart = Full with { FadeIn = Seconds(1) };
        Assert.That(KsContinuousSoundPlanner.LoopFadeInGain(withStart, playback, Seconds(10.5)), Is.EqualTo(1f),
            "a start clip is the fade-in: the loop comes in at full volume");
    }

    [Test]
    public void TestTheCollectionPickIsStable()
    {
        var first = KsContinuousSoundPlanner.PickIndex(8, 1234, Seconds(56.789), "KsSomeSound", 0);
        Assert.That(KsContinuousSoundPlanner.PickIndex(8, 1234, Seconds(56.789), "KsSomeSound", 0), Is.EqualTo(first),
            "the same emitter, time, sound and clip always pick the same file");

        var picks = new HashSet<int>();
        for (var netId = 0; netId < 200; netId++)
        {
            var pick = KsContinuousSoundPlanner.PickIndex(8, netId, Seconds(56.789), "KsSomeSound", 0);
            Assert.That(pick, Is.InRange(0, 7));
            picks.Add(pick);
        }

        Assert.That(picks, Has.Count.GreaterThan(4), "different emitters spread over the collection");
        Assert.That(KsContinuousSoundPlanner.PickIndex(1, 1234, Seconds(1), "KsSomeSound", 0), Is.Zero);
    }

    /// <summary>
    ///     Playback of a sound that turned on at <paramref name="since"/> and is looping by <paramref name="now"/>.
    /// </summary>
    private static KsContinuousSoundPlayback LoopingSince(TimeSpan since, TimeSpan now, KsContinuousSoundTimings? timings = null)
    {
        Join(timings ?? Full, since, now, out var playback);
        Assert.That(playback.Phase, Is.EqualTo(KsContinuousSoundPhase.Loop), "setup: the sound should be looping");
        return playback;
    }
}
