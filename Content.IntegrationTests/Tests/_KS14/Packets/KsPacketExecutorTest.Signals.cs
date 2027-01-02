using System.Threading.Tasks;
using Content.Server._KS14.Packet.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Packets;

/// <summary>
///     Listeners that send signals themselves, which run inside the sender's.
/// </summary>
public sealed partial class KsPacketExecutorTest
{
    /// <summary>
    ///     Such listeners run inside one another on the main thread, past the device links' own limit. The script's
    ///         statement limit counts all of them together, and so has to end it.
    /// </summary>
    [TestCase(1, Description = "endless chain")]
    [TestCase(3, Description = "each run starts several others")]
    public async Task ListenerSignallingItselfStops(int signalsPerRun)
    {
        Entity<PacketExecutorComponent> executor = default;
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            executor = SpawnExecutor(testMap.MapCoords); // Only one on a map has an address of its own.
            executor.Comp.MaximumExecutionStatements = 100;
            executor.Comp.MemoryAllocation = 100_000_000; // Only the statements end it.
            Execute(executor, $@"
                function onSignal() {{
                    log('heard');
                    for (var i = 0; i < {signalsPerRun}; i++) send_signal(SELF_FREQ, SELF_ADD, '{SinkPort}');
                }}
                listen(0, 'onSignal');");
            // As frequency(SELF_FREQ, 'ALLOW') does. Not in the script, since frequencies have no values before a round.
            var networkComponent = SEntMan.GetComponent<PacketNetworkComponent>(executor);
            networkComponent.ListeningFrequencies.Add(networkComponent.Frequency);

            Signal(executor);
            var log = TakeLog(executor);
            Assert.That(CountOf(log, "heard"), Is.InRange(2, executor.Comp.MaximumExecutionStatements),
                "The listener should hear itself, and only as often as the script's limits let it.");

            Signal(executor);
            Assert.That(TakeLog(executor), Does.Contain("heard"), "The executor stayed deaf afterwards.");
        });
    }

    private static int CountOf(string text, string part)
    {
        return text.Split(part).Length - 1;
    }
}
