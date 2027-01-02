#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.NPC;
using Content.Server.NPC.Systems;
using Content.Shared.NPC.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     <see cref="NPCUtilitySystem.KsGetHighest"/> picks what <see cref="UtilityResult.GetHighest"/> picks, and leaves
///         the blackboard as <see cref="NPCUtilitySystem.GetEntities"/> does.
/// </summary>
public sealed class KsNpcGetHighestTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    [TestPrototypes]
    private const string Prototypes = @"
- type: npcFaction
  id: KsHighestOwn
  hostile: [ KsHighestFoe ]

- type: npcFaction
  id: KsHighestFoe

- type: entity
  id: KsHighestOwnMob
  components:
  - type: NpcFactionMember
    factions: [ KsHighestOwn ]

- type: entity
  id: KsHighestFoeMob
  components:
  - type: NpcFactionMember
    factions: [ KsHighestFoe ]

- type: utilityQuery
  id: KsHighestTies
  query:
  - !type:NearbyHostilesQuery

- type: utilityQuery
  id: KsHighestNearest
  query:
  - !type:NearbyHostilesQuery
  considerations:
  - !type:TargetDistanceCon
    curve: !type:QuadraticCurve
      slope: -1
      exponent: 1
      yOffset: 1

- type: utilityQuery
  id: KsHighestLimited
  limit: 1
  query:
  - !type:NearbyHostilesQuery
  considerations:
  - !type:TargetDistanceCon
    curve: !type:QuadraticCurve
      slope: 1
      exponent: 2
      yOffset: 0.1
  - !type:TargetDistanceCon
    curve: !type:QuadraticCurve
      slope: -1
      exponent: 1
      yOffset: 1

- type: utilityQuery
  id: KsHighestNothingScores
  query:
  - !type:NearbyHostilesQuery
  considerations:
  - !type:TargetDistanceCon
    curve: !type:QuadraticCurve
      slope: 0
      exponent: 1
";

    private static readonly string[] Queries =
    {
        "KsHighestTies", "KsHighestNearest", "KsHighestLimited", "KsHighestNothingScores",
    };

    [Test]
    public async Task TestSamePick()
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var map = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var utilitySystem = entManager.System<NPCUtilitySystem>();
            var factionSystem = entManager.System<NpcFactionSystem>();
            var random = new System.Random(1);
            var picked = new HashSet<string>();

            EntityUid Spawn(string prototype, Vector2 position)
            {
                return entManager.SpawnEntity(prototype, new MapCoordinates(position, map.MapId));
            }

            var ownerUid = Spawn("KsHighestOwnMob", Vector2.Zero);

            void Compare(string when)
            {
                foreach (var query in Queries)
                {
                    var blackboard = new NPCBlackboard();
                    blackboard.SetValue(NPCBlackboard.Owner, ownerUid);
                    blackboard.SetValue(NPCBlackboard.UtilityTarget, ownerUid);
                    var other = blackboard.ShallowClone();

                    var expected = utilitySystem.GetEntities(blackboard, query).GetHighest();
                    Assert.That(utilitySystem.KsGetHighest(other, query), Is.EqualTo(expected), $"{query}, {when}");
                    Assert.That(other.ContainsKey(NPCBlackboard.UtilityTarget),
                        Is.EqualTo(blackboard.ContainsKey(NPCBlackboard.UtilityTarget)), $"{query}, {when}");

                    if (expected.IsValid())
                        picked.Add(query);
                }
            }

            Compare("no candidates");

            for (var i = 0; i < 40; i++)
            {
                var uid = Spawn("KsHighestFoeMob", new Vector2(random.NextSingle() * 12f - 6f, random.NextSingle() * 12f - 6f));
                factionSystem.AggroEntity(ownerUid, uid);
                Compare($"{i + 1} candidates");
            }

            Assert.That(picked, Is.EquivalentTo(new[] { "KsHighestTies", "KsHighestNearest", "KsHighestLimited" }));
        });
    }
}
