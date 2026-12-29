using System;
using Content.Client._KS14.Extraction.ExfilHud;
using Content.Shared._KS14.Extraction.Response;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     When the exfil panel's damping override alert is out, what it says, and when it flashes.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidOverrideAlert))]
public sealed class KsRaidOverrideAlertTest
{
    private static readonly EntityUid Map = new(7);
    private static readonly TimeSpan Start = TimeSpan.FromSeconds(100);

    // The middle of the first pulse of a flash, by which a flash that began is well seen.
    private static readonly TimeSpan Moment = KsRaidExfilRowFlashes.FlashTime / 6;

    private KsRaidOverrideAlert _alert = default!;

    [SetUp]
    public void SetUp()
    {
        _alert = new KsRaidOverrideAlert();
    }

    private void Update(TimeSpan now, KsRaidResonatorControlStage stage, bool isPurging = false)
    {
        _alert.Update(now, Map, stage, isPurging);
    }

    private void AssertFlashesFrom(TimeSpan now, string reason)
    {
        Assert.That(_alert.GetFlashStrength(now + Moment), Is.GreaterThan(0.5f), reason);
        Assert.That(_alert.GetFlashStrength(now + KsRaidExfilRowFlashes.FlashTime), Is.Zero, "and then stops");
    }

    [Test]
    public void FlashesAsItAppearsAndAtEachChange()
    {
        Update(Start, KsRaidResonatorControlStage.Idle);
        Assert.That(_alert.IsOut, Is.False, "no override, no alert");

        Update(Start, KsRaidResonatorControlStage.WindingUp);
        Assert.That((_alert.IsOut, _alert.Kind), Is.EqualTo((true, KsRaidOverrideAlertKind.Requested)));
        AssertFlashesFrom(Start, "it appeared");

        // Nothing new: the flash isn't started over.
        var later = Start + TimeSpan.FromSeconds(30);
        Update(later, KsRaidResonatorControlStage.WindingUp);
        Assert.That(_alert.GetFlashStrength(later + Moment), Is.Zero, "nothing happened");

        Update(later, KsRaidResonatorControlStage.Running);
        Assert.That((_alert.IsOut, _alert.Kind), Is.EqualTo((true, KsRaidOverrideAlertKind.Active)));
        AssertFlashesFrom(later, "it changed");
    }

    [TestCase(KsRaidResonatorControlStage.WindingUp)]
    [TestCase(KsRaidResonatorControlStage.Running)]
    public void SaysItWasStoppedAndThenGoes(KsRaidResonatorControlStage stage)
    {
        Update(Start, stage);
        var stopped = Start + TimeSpan.FromSeconds(30);
        Update(stopped, KsRaidResonatorControlStage.Idle);
        Assert.That((_alert.IsOut, _alert.Kind), Is.EqualTo((true, KsRaidOverrideAlertKind.Withdrawn)));
        AssertFlashesFrom(stopped, "it was stopped");
        Assert.That(KsRaidOverrideAlert.WithdrawnTime, Is.GreaterThan(KsRaidExfilRowFlashes.FlashTime), "it can be read once the flash is over");

        Update(stopped + KsRaidOverrideAlert.WithdrawnTime * 0.9, KsRaidResonatorControlStage.Idle);
        Assert.That(_alert.IsOut, Is.True, "still there");

        Update(stopped + KsRaidOverrideAlert.WithdrawnTime, KsRaidResonatorControlStage.Idle);
        Assert.That((_alert.IsOut, _alert.Kind), Is.EqualTo((false, KsRaidOverrideAlertKind.Withdrawn)), "it folds away with its words on it");

        Update(stopped + KsRaidOverrideAlert.WithdrawnTime * 2, KsRaidResonatorControlStage.Idle);
        Assert.That(_alert.IsOut, Is.False, "and stays away");
    }

    /// <summary>
    ///     The words turn dark for the bright part of each flash and back, without a jump from one frame to the next, and
    ///         without lingering between the two, where they are hard to read.
    /// </summary>
    [Test]
    public void WordsFadeWithTheFlash()
    {
        const float frameTime = 1f / 60f;
        const float maxChange = 0.25f; // a frame
        const float maxUnreadableShare = 0.2f; // of the flash

        var previous = 0f;
        var highest = 0f;
        var betweenTime = 0f;
        var flashTime = (float)KsRaidExfilRowFlashes.FlashTime.TotalSeconds;
        for (var elapsed = 0f; elapsed <= flashTime + frameTime; elapsed += frameTime)
        {
            var darkness = KsRaidOverrideAlert.GetTextDarkness(KsRaidExfilRowFlashes.GetStrength(TimeSpan.FromSeconds(elapsed)));
            Assert.That(MathF.Abs(darkness - previous), Is.LessThan(maxChange), $"it jumps {elapsed} s in");
            if (darkness is > 0.25f and < 0.75f)
                betweenTime += frameTime;

            highest = MathF.Max(highest, darkness);
            previous = darkness;
        }

        Assert.That(highest, Is.EqualTo(1f), "black on the brightest");
        Assert.That(previous, Is.Zero, "and its own colour after");
        Assert.That(betweenTime / flashTime, Is.LessThan(maxUnreadableShare), "it doesn't linger between");
    }

    /// <summary>
    ///     The override ends with the pulse it brought forward, which is not it being stopped.
    /// </summary>
    [Test]
    public void ThePulseIsNotAWithdrawal()
    {
        Update(Start, KsRaidResonatorControlStage.Running);
        Update(Start + TimeSpan.FromSeconds(30), KsRaidResonatorControlStage.Idle, isPurging: true);
        Assert.That((_alert.IsOut, _alert.Kind), Is.EqualTo((false, KsRaidOverrideAlertKind.Active)));
    }

    /// <summary>
    ///     A player taken from one raid to another isn't told that the first one's override was stopped.
    /// </summary>
    [Test]
    public void AnotherRaidStartsAfresh()
    {
        Update(Start, KsRaidResonatorControlStage.Running);
        _alert.Update(Start + TimeSpan.FromSeconds(1), new EntityUid(8), KsRaidResonatorControlStage.Idle, isPurging: false);
        Assert.That((_alert.IsOut, _alert.Kind), Is.EqualTo((false, KsRaidOverrideAlertKind.Active)), "it folds away with its words on it");
    }
}
