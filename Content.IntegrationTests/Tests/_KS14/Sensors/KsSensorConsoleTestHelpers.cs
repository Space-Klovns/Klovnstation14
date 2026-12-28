#nullable enable
using Content.IntegrationTests.Pair;
using Content.Server._KS14.Sensors.Consoles;
using Content.Shared.Shuttles.BUIStates;
using Content.Shared.Shuttles.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Sensors;

/// <summary>
///     What the sensor tests need of an open shuttle console.
/// </summary>
public static class KsSensorConsoleTestHelpers
{
    /// <summary>
    ///     Runs until the console is next sent a state, and returns that. Once nothing changes any more, that is because the
    ///         last one got old, so the next such state is <see cref="KsSensorCoverageSystem.MaxCoverageAge"/> away: a test
    ///         that expects no state, or one with another cause, has that long to look.
    /// </summary>
    public static async Task<ShuttleBoundUserInterfaceState> RunUntilRefreshed(TestPair pair, EntityUid consoleUid)
    {
        ShuttleBoundUserInterfaceState? before = null;
        await pair.Server.WaitPost(() => before = GetState(pair, consoleUid));

        var latest = before;
        var ticks = KsSensorCoverageSystem.MaxCoverageAge / pair.Server.Timing.TickPeriod * 2;
        for (var tick = 0; tick < ticks && ReferenceEquals(latest, before); tick++)
        {
            await pair.RunTicksSync(1);
            await pair.Server.WaitPost(() => latest = GetState(pair, consoleUid));
        }

        Assert.That(latest, Is.Not.SameAs(before), "a watched console was never sent a fresh state on a quiet map");
        return latest!;
    }

    private static ShuttleBoundUserInterfaceState GetState(TestPair pair, EntityUid consoleUid)
    {
        Assert.That(pair.Server.System<SharedUserInterfaceSystem>().TryGetUiState(consoleUid, ShuttleConsoleUiKey.Key, out ShuttleBoundUserInterfaceState? state),
            "the console has no state");
        return state!;
    }
}
