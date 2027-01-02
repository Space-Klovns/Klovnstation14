#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Content.IntegrationTests.Pair;
using Robust.Shared;
using Robust.Shared.ContentPack;
using Robust.Shared.Log;
using Robust.Shared.Replays;

namespace Content.IntegrationTests.Tests._KS14.Audio;

public static class KsReplayRecordingProbe
{
    /// <summary>
    ///     Runs <paramref name="action"/> while the client records a replay, and counts the sounds it put in the
    ///         recording. Nothing ticks in between, so they are all still queued to be written.
    /// </summary>
    public static async Task<int> SoundsRecordedAsync(TestPair pair, Action action)
    {
        var client = pair.Client;
        var recordingManager = client.ResolveDependency<IReplayRecordingManager>();
        var recorded = 0;

        // A client only records once its player is in the game, and test servers don't allow it. The pool puts the
        // cvar back.
        await pair.Server.WaitPost(() =>
        {
            pair.Server.PlayerMan.JoinGame(pair.Player!);
            pair.Server.CfgMan.SetCVar(CVars.ReplayClientRecordingEnabled, true);
        });
        await pair.RunTicksSync(5);

        await client.WaitAssertion(() =>
        {
            // Test builds carry no build information, which recording warns about and a test would fail on.
            var sawmill = client.ResolveDependency<ILogManager>().GetSawmill("replay");
            var level = sawmill.Level;
            sawmill.Level = LogLevel.Error;

            Assert.That(recordingManager.TryStartRecording(client.ResolveDependency<IResourceManager>().UserData, name: "ks-sound-replay-test", overwrite: true),
                "the test could not start a recording");
            try
            {
                action();

                // The engine has no way to ask what is queued.
                var queue = recordingManager.GetType().BaseType!.GetField("_queuedMessages", BindingFlags.Instance | BindingFlags.NonPublic)!;
                recorded = ((List<object>)queue.GetValue(recordingManager)!)
                    .Count(message => message.GetType().Name.StartsWith("PlayAudio", StringComparison.Ordinal));
            }
            finally
            {
                recordingManager.StopRecording();
                sawmill.Level = level;
            }
        });
        await recordingManager.WaitWriteTasks();
        return recorded;
    }
}
