using System.Threading.Tasks;
using Content.Server._KS14.Packet;
using Content.Server._KS14.Packet.Components;
using Content.Shared._KS14.Packets;
using Content.Shared.Interaction;
using NUnit.Framework;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Packets;

/// <summary>
///     The handheld configurator, which saves devices' addresses.
/// </summary>
public sealed partial class KsPacketExecutorTest
{
    [Test]
    public async Task ConfiguratorSavesOnlyDevicesInReach()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var device = SpawnExecutor(testMap.MapCoords);
            var frequency = SEntMan.GetComponent<PacketNetworkComponent>(device).Frequency;
            var user = SEntMan.SpawnEntity(null, testMap.MapCoords);
            var configurator = SEntMan.SpawnEntity(null, testMap.MapCoords);
            var configuratorComponent = SEntMan.AddComponent<PacketNetworkConfiguratorComponent>(configurator);
            configuratorComponent.Mode = ConfiguratorMode.Save;
            configuratorComponent.ActiveFrequency = Server.System<PacketSystem>().GetFrequency(frequency);

            Interact(canReach: false);
            Assert.That(configuratorComponent.Addresses, Is.Empty, "The configurator saved a device out of reach.");
            Interact(canReach: true);
            Assert.That(configuratorComponent.Addresses, Has.Count.EqualTo(1));

            void Interact(bool canReach)
            {
                var coordinates = SEntMan.GetComponent<TransformComponent>(device).Coordinates;
                SEntMan.EventBus.RaiseLocalEvent(configurator,
                    new AfterInteractEvent(user, configurator, device, coordinates, canReach));
            }
        });
    }
}
