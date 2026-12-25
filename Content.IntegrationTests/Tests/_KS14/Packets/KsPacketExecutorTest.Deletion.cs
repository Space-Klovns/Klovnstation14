using System.Threading.Tasks;
using Content.Server._KS14.Packet;
using Content.Server._KS14.Packet.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Packets;

/// <summary>
///     What is left of a packet device once it is deleted.
/// </summary>
public sealed partial class KsPacketExecutorTest
{
    [Test]
    public async Task PingFindsNoDeletedDevices()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var packetSystem = Server.System<PacketSystem>();
            var sender = SpawnExecutor(testMap.MapCoords);
            var frequency = packetSystem.GetFrequency(SEntMan.GetComponent<PacketNetworkComponent>(sender).Frequency);
            var deleted = SpawnExecutor(testMap.MapCoords);
            var address = SEntMan.GetComponent<PacketNetworkComponent>(deleted).Address;
            Assert.That(packetSystem.TryGetReceiver(address, out _), "precondition: the device has an address");

            SEntMan.DeleteEntity(deleted);

            Assert.That(packetSystem.TryRandomReceiver(sender, frequency, 10, out var receiver), "The sender itself is still in range.");
            Assert.That(receiver.Owner, Is.EqualTo(sender.Owner));
        });
    }

    [Test]
    public async Task DeletedExecutorStopsItsScripts()
    {
        Entity<PacketExecutorComponent> executor = default;
        await Server.WaitAssertion(() =>
        {
            executor = SpawnExecutor();
            Execute(executor, @"
                async function loop() { while (true) { await sleep(10); init_widget(new Widget('looped')); } }
                loop();");
        });
        await WaitForWidget(executor, "looped");

        await Server.WaitPost(() => SEntMan.DeleteEntity(executor));
        // A run that was past its wait when the executor was deleted may still end.
        await Task.Delay(100);
        executor.Comp.Widgets.Clear();

        await Task.Delay(500);
        Assert.That(executor.Comp.Widgets, Is.Empty, "The deleted executor's script went on.");
    }
}
