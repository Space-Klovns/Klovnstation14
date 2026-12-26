#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared.NPC.Systems;
using Robust.Server.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     <see cref="NpcFactionSystem.KsAddNearbyHostiles"/> must list what
///         <see cref="NpcFactionSystem.GetNearbyHostiles(Entity{Content.Shared.NPC.Components.NpcFactionMemberComponent?, Content.Shared.NPC.Components.FactionExceptionComponent?}, float)"/>
///         does, in the same order: utility queries break ties and apply their limit by it.
/// </summary>
public sealed class KsNpcAddNearbyHostilesTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private const float Range = 8f;

    [TestPrototypes]
    private const string Prototypes = @"
- type: npcFaction
  id: KsGatherOwn
  hostile: [ KsGatherFoe ]
  friendly: [ KsGatherFriend ]

- type: npcFaction
  id: KsGatherFoe

- type: npcFaction
  id: KsGatherFriend

- type: entity
  id: KsGatherOwnMob
  components:
  - type: NpcFactionMember
    factions: [ KsGatherOwn ]

- type: entity
  id: KsGatherFoeMob
  components:
  - type: NpcFactionMember
    factions: [ KsGatherFoe ]

- type: entity
  id: KsGatherFriendMob
  components:
  - type: NpcFactionMember
    factions: [ KsGatherFriend, KsGatherFoe ]
";

    private List<EntityUid> Old(NpcFactionSystem factionSystem, EntityUid ownerUid)
    {
        var set = new HashSet<EntityUid>();
        foreach (var uid in factionSystem.GetNearbyHostiles(ownerUid, Range))
        {
            set.Add(uid);
        }

        return new List<EntityUid>(set);
    }

    private List<EntityUid> New(NpcFactionSystem factionSystem, EntityUid ownerUid)
    {
        var set = new HashSet<EntityUid>();
        factionSystem.KsAddNearbyHostiles(ownerUid, Range, set);
        return new List<EntityUid>(set);
    }

    [Test]
    public async Task TestSameSequence()
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var map = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var factionSystem = entManager.System<NpcFactionSystem>();
            var containerSystem = entManager.System<SharedContainerSystem>();

            EntityUid Spawn(string prototype, float x, float y)
            {
                return entManager.SpawnEntity(prototype, new MapCoordinates(new Vector2(x, y), map.MapId));
            }

            var ownerUid = Spawn("KsGatherOwnMob", 0f, 0f);
            var foes = new List<EntityUid>();
            for (var i = 0; i < 12; i++)
            {
                foes.Add(Spawn("KsGatherFoeMob", i % 4 - 2, i / 4 - 1));
            }

            var friendUid = Spawn("KsGatherFriendMob", 1f, 2f);
            Spawn("KsGatherOwnMob", 2f, 2f);

            var lockerUid = Spawn(null!, 3f, 0f);
            var lockedUid = Spawn("KsGatherFoeMob", 3f, 0f);
            var container = containerSystem.EnsureContainer<Container>(lockerUid, "locker");
            Assert.That(containerSystem.Insert(lockedUid, container));

            // Without an exception component.
            Assert.That(New(factionSystem, ownerUid), Is.EqualTo(Old(factionSystem, ownerUid)));
            Assert.That(New(factionSystem, ownerUid), Has.Member(lockedUid).And.Member(foes[0]).And.No.Member(friendUid));

            var ignoredUid = foes[3];
            var farUid = Spawn("KsGatherFoeMob", 40f, 0f);
            var farFriendUid = Spawn("KsGatherFriendMob", -40f, 0f);
            factionSystem.IgnoreEntity(ownerUid, ignoredUid);
            factionSystem.AggroEntity(ownerUid, farUid);
            factionSystem.AggroEntity(ownerUid, farFriendUid);
            factionSystem.AggroEntity(ownerUid, ownerUid);
            factionSystem.AggroEntity(ownerUid, foes[5]);

            var expected = Old(factionSystem, ownerUid);
            Assert.That(expected, Has.Member(farUid).And.Member(farFriendUid).And.Member(ownerUid).And.No.Member(ignoredUid));
            Assert.That(New(factionSystem, ownerUid), Is.EqualTo(expected));
        });
    }
}
