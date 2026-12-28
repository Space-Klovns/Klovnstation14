#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Anomaly.Systems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Disposal.Components;
using Content.Shared.Item;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Anomaly;

/// <summary>
///     A gauntlet shoves what it hits into a disposal unit that can take it, and leaves it as it was with none.
/// </summary>
[TestOf(typeof(GorillaShoveSystem))]
public sealed class KsGorillaShoveTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly EntProtoId DisposalUnit = "DisposalUnit";
    private readonly EntProtoId _gauntlet = "KsGorillaShoveTestGauntlet";
    private readonly EntProtoId _core = "KsGorillaShoveTestCore";
    private readonly EntProtoId _anomaly = "KsGorillaShoveTestAnomaly";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsGorillaShoveTestGauntlet
  components:
  - type: GorillaGauntlet
  - type: ItemSlots
    slots:
      core_slot:
        name: anomaly-gorilla-core-slot-name
  - type: ContainerContainer
    containers:
      core_slot: !type:ContainerSlot

- type: entity
  parent: BaseItem
  id: KsGorillaShoveTestCore
  components:
  - type: AnomalyCore

- type: entity
  id: KsGorillaShoveTestAnomaly
  components:
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.3
        layer:
        - MobLayer
  - type: GorillaDisposal
";

    [Test]
    public async Task TestOnlyAnAnchoredUnitTakesAnAnomaly([Values] bool anchoredUnit)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var transformSystem = SEntMan.System<SharedTransformSystem>();
            var coordinates = new EntityCoordinates(map.Grid, 0.5f, 0.5f);
            var userUid = SEntMan.SpawnEntity(null, coordinates);
            var gauntletUid = SEntMan.SpawnEntity(_gauntlet, coordinates);
            var coreUid = SEntMan.SpawnEntity(_core, coordinates);
            Assert.That(SEntMan.System<ItemSlotsSystem>().TryInsert(gauntletUid, "core_slot", coreUid, user: null), "precondition: the gauntlet has its core");

            var anomalyUid = SEntMan.SpawnEntity(_anomaly, coordinates);
            var looseUid = SEntMan.SpawnEntity(DisposalUnit, coordinates);
            transformSystem.Unanchor(looseUid);
            Assert.That(SEntMan.GetComponent<TransformComponent>(looseUid).Anchored, Is.False, "precondition: a loose unit");

            EntityUid? unitUid = null;
            if (anchoredUnit)
                unitUid = SEntMan.SpawnEntity(DisposalUnit, coordinates);

            var hitEvent = new MeleeHitEvent(new List<EntityUid> { anomalyUid }, userUid, gauntletUid, new DamageSpecifier(), null);
            SEntMan.EventBus.RaiseLocalEvent(gauntletUid, hitEvent);

            if (unitUid is { } takingUid)
            {
                Assert.That(SEntMan.GetComponent<DisposalUnitComponent>(takingUid).Container.ContainedEntities, Does.Contain(anomalyUid),
                    "a unit bolted down takes it, whatever loose one stands beside it");
                return;
            }

            Assert.That(hitEvent.Handled, Is.False);
            Assert.That(SEntMan.HasComponent<ItemComponent>(anomalyUid), Is.False, "with no unit to take it, the anomaly is not made an item");
            Assert.That(SEntMan.GetComponent<PhysicsComponent>(anomalyUid).BodyType, Is.EqualTo(BodyType.Static), "nor set loose");
        });
    }
}
