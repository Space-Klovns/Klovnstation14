#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client.Popups;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Devices;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Response;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Devices;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Robust.Shared.Audio.Components;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The watch on its wearer's client: warnings and routine buzzes on the client's own clock, matched to the server's.
/// </summary>
public sealed partial class KsRaidWatchTest
{
    /// <summary>
    ///     What every buzz starts with, whatever time it tells.
    /// </summary>
    private string BuzzStart()
    {
        var text = Message("ks-extraction-watch-buzz", ("minutes", MinutesSentinel), ("seconds", SecondsSentinel));
        var start = text[..text.IndexOf(MinutesSentinel.ToString(), StringComparison.Ordinal)];
        Assert.That(start, Is.Not.Empty, "precondition: the buzz has words before its time");
        return start;
    }

    /// <summary>
    ///     The buzzes the client shows. Only the watch's own: a pooled pair can hold others' creatures, whose popups are
    ///         no business of these tests.
    /// </summary>
    private async Task<List<string>> GetBuzzes()
    {
        var start = BuzzStart();
        return (await GetAllLabels()).Where(label => label.StartsWith(start, StringComparison.Ordinal)).ToList();
    }

    /// <summary>
    ///     Whether a buzz, whatever time it tells, shows within the ticks.
    /// </summary>
    private async Task<bool> BuzzesWithin(int capTicks)
    {
        var start = BuzzStart();
        var buzzed = false;
        for (var tick = 0; tick < capTicks && !buzzed; tick++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() => buzzed = CEntMan.System<PopupSystem>().WorldLabels.Any(label => label.Text.StartsWith(start, StringComparison.Ordinal)));
        }

        return buzzed;
    }


    private async Task<TimeSpan> ServerTime()
    {
        var now = TimeSpan.Zero;
        await Server.WaitPost(() => now = Server.ResolveDependency<IGameTiming>().CurTime);
        return now;
    }

    /// <summary>
    ///     Runs both sides until the server's clock is within <paramref name="lead"/> of <paramref name="time"/>:
    ///         with a tick's lead, the next server tick is the one it is due on.
    /// </summary>
    private async Task RunUntilWithin(TimeSpan time, TimeSpan lead)
    {
        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, (float) (time - await ServerTime()).TotalSeconds + 1f);
        for (var tick = 0; tick < capTicks && await ServerTime() < time - lead; tick++)
        {
            await Pair.RunTicksSync(1);
        }
    }

    /// <summary>
    ///     A warning the raid lists is given by the wearer's client on its own clock, from the networked end time and
    ///         warnings: it shows while the server stands a tick short of it. (The server's own warning comes from the
    ///         rule, which this test's hand-raised raid has none of.)
    /// </summary>
    [Test]
    public async Task ClientGivesTheWarningOnItsOwnClock()
    {
        await SetUp();
        var warning = TimeSpan.FromSeconds(60);
        var lead = Server.ResolveDependency<IGameTiming>().TickPeriod;

        await StartRaid(warning + TimeSpan.FromSeconds(3), _raidMapUid, new List<TimeSpan> { warning });
        await Pair.RunTicksSync(2);

        var end = TimeSpan.Zero;
        await Server.WaitPost(() => end = SEntMan.GetComponent<KsRaidWatchComponent>(_watchUid).EndTime);
        await RunUntilWithin(end - warning, lead);
        Assert.That(await CountLabels(BuzzMessage(1, 0)), Is.Zero, "precondition: the warning is not due yet");

        await Client.WaitRunTicks(KsRaidTestHelpers.ClientOnlyTicks);
        Assert.That(await ServerTime(), Is.LessThan(end - warning), "precondition: the server has not reached the warning");
        Assert.That(await CountLabels(BuzzMessage(1, 0)), Is.EqualTo(1), "the wearer's client should give the warning on its own clock");
    }

    /// <summary>
    ///     The routine buzz shows on the wearer's client on the tick it is due, before the server gets there; the
    ///         server's popup for the same tick is then matched to it, not shown again.
    /// </summary>
    [Test]
    public async Task ClientRoutineBuzzIsMatchedNotDoubled()
    {
        await SetUp();
        var lead = Server.ResolveDependency<IGameTiming>().TickPeriod;
        await StartRaid(TimeSpan.FromMinutes(10), _raidMapUid);
        await Pair.RunTicksSync(2);

        var nextBuzz = TimeSpan.Zero;
        await Server.WaitPost(() => nextBuzz = SEntMan.GetComponent<KsRaidWatchComponent>(_watchUid).NextBuzz);
        await RunUntilWithin(nextBuzz, lead);
        Assert.That(await CountBuzzes(), Is.Zero, "precondition: the buzz is not due yet");

        await Client.WaitRunTicks(KsRaidTestHelpers.ClientOnlyTicks);
        Assert.That(await ServerTime(), Is.LessThan(nextBuzz), "precondition: the server has not reached the buzz");
        Assert.That(await CountBuzzes(), Is.EqualTo(1), "the wearer's client should buzz on its own clock");

        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, 1f));
        Assert.That(await ServerTime(), Is.GreaterThan(nextBuzz), "precondition: the server has buzzed too");
        Assert.That(await CountBuzzes(), Is.EqualTo(1), "the server's buzz should be matched to the client's, not shown twice");
    }

    /// <summary>
    ///     Buzz popups showing, whatever time they tell.
    /// </summary>
    private async Task<int> CountBuzzes()
    {
        var text = Message("ks-extraction-watch-buzz", ("minutes", MinutesSentinel), ("seconds", SecondsSentinel));
        var start = text[..text.IndexOf(MinutesSentinel.ToString(), StringComparison.Ordinal)];
        var count = 0;
        await Client.WaitPost(() => count = CEntMan.System<PopupSystem>().WorldLabels.Count(label => label.Text.StartsWith(start, StringComparison.Ordinal)));
        return count;
    }
}
