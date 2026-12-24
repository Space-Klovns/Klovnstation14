using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Packet;
using Content.Server._KS14.Packet.Components;
using Content.Server._KS14.Packet.States.Calls;
using Content.Server.DeviceLinking.Systems;
using Content.Server.Materials;
using Content.Shared._KS14.Packets.BUI;
using Content.Shared.DeviceLinking;
using Content.Shared.Materials;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Packets;

/// <summary>
///     Scripts, widget messages and calls of the packet executor. All of them come from players.
/// </summary>
[TestFixture]
[TestOf(typeof(PacketSystem))]
public sealed class KsPacketExecutorTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    private const string ExecutorId = "KsPacketTestExecutor";
    private const string StorageId = "KsPacketTestStorage";
    private const string SourceId = "KsPacketTestSource";

    [TestPrototypes]
    private const string Prototypes = @$"
- type: entity
  id: {ExecutorId}
  components:
  - type: UserInterface
  - type: PacketExecutor
    executionCooldown: 0
    modules:
    - BasePacketModule
    - NetworkPacketModule
  - type: PacketNetwork
    frequency: ExecutorFrequency

- type: entity
  id: {StorageId}
  components:
  - type: MaterialStorage

- type: entity
  id: {SourceId}
  components:
  - type: DeviceLinkSource
    ports:
    - Pressed
";

    private static readonly ProtoId<MaterialPrototype> Steel = "Steel";

    [Test]
    public async Task ExtractingNegativeAmountAddsNoMaterial()
    {
        const int stored = 500;
        var storageSystem = Server.System<MaterialStorageSystem>();
        var testMap = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var storageUid = SEntMan.SpawnEntity(StorageId, testMap.GridCoords);
            Assert.That(storageSystem.TryChangeMaterialAmount(storageUid, Steel, stored), Is.True);

            Extract(storageUid, [Steel], [-100]);
            Assert.That(storageSystem.GetMaterialAmount(storageUid, Steel), Is.EqualTo(stored),
                "Extracting a negative amount changed what the machine stores.");

            Extract(storageUid, [Steel, Steel], [100]);
            Assert.That(storageSystem.GetMaterialAmount(storageUid, Steel), Is.EqualTo(stored - 100),
                "A material without an amount should be skipped, and the one with an amount extracted.");
        });
    }

    private void Extract(EntityUid storageUid, string[] materials, int[] amount)
    {
        var call = new LatheExtractCall { Materials = materials, Amount = amount };
        call.UpdateCall(storageUid, Server.System<PacketSystem>(), (EntityManager)SEntMan, SProtoMan, new PacketExecutorComponent());
    }
}
