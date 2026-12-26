#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Squad;
using Content.Server._KS14.NPC.Squad.Tactics;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Shared._KS14.NPC;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     Squad-size thresholds that used to be literals in <c>NpcSquadTacticsSystem</c> are read from the squad's
///         <see cref="NpcSquadTacticsSettings"/>: a prototype that sets <c>fightMinMembers</c> changes when a squad gathers a fight.
/// </summary>
public sealed class KsNpcSquadTacticsSettingsLiveTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly string _defaultMob = "KsSquadSettingsLiveTestMob";
    private readonly string _pickyMob = "KsSquadSettingsLiveTestMobPicky";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsSquadSettingsLiveTestMob
  components:
  - type: Gun # a gun in hand, as far as anyone asks: only the armed go in
  - type: NpcSquadMember
    tactics:
      pushing: true

- type: entity
  parent: KsSquadSettingsLiveTestMob
  id: KsSquadSettingsLiveTestMobPicky
  components:
  - type: NpcSquadMember
    tactics:
      fightMinMembers: 3
";

    /// <summary>
    ///     A pair of pushers on a blast push with the default <c>fightMinMembers</c> of 2, and stay put when the squad wants three.
    /// </summary>
    [TestCase(false, true)]
    [TestCase(true, false)]
    public async Task TestFightMinMembersDecidesWhetherAPairGathersAFight(bool picky, bool pushes)
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var tacticsSystem = entManager.System<NpcSquadTacticsSystem>();
        var orderSystem = entManager.System<NpcSquadOrderSystem>();
        var map = await Pair.CreateTestMap();
        var members = new List<EntityUid>();
        EntityUid gridUid = default, hostileUid = default;

        await server.WaitPost(() =>
        {
            tacticsSystem.UpdatesPaused = true;
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-12, -8), new Vector2i(12, 8)).Owner;
            members.Add(SpawnAt(entManager, picky ? _pickyMob : _defaultMob, gridUid, -6, 0));
            members.Add(SpawnAt(entManager, picky ? _pickyMob : _defaultMob, gridUid, -6, 1));
        });

        await Pair.RunTicksSync(240); // for the squad to form

        await server.WaitAssertion(() =>
        {
            var squadSystem = entManager.System<NpcSquadSystem>();
            Assert.That(members.Select(memberUid => squadSystem.GetSquadOrSelf(memberUid)).Distinct().Count(), Is.EqualTo(1),
                "the test needs them in one squad");
            hostileUid = SpawnAt(entManager, NanoTrasenMob, gridUid, 1, 0);

            var now = Robust.Shared.IoC.IoCManager.Resolve<IGameTiming>().CurTime;
            var hostileCoordinates = entManager.GetComponent<TransformComponent>(hostileUid).Coordinates;
            var perceptionSystem = entManager.System<NpcPerceptionSystem>();

            foreach (var memberUid in members)
            {
                perceptionSystem.SetContact(memberUid, hostileUid, new NpcContact(NpcContactState.Visible,
                    now, now, now, hostileCoordinates, default, null, Reacted: true, ReactAt: now));
            }

            tacticsSystem.NoteBlast(members[0], hostileCoordinates);
            tacticsSystem.UpdateNow();

            var pushing = members.Count(memberUid => orderSystem.TryGetOrder(memberUid, out var order) && order.Kind == NpcOrderKind.Push);
            Assert.That(pushing > 0, Is.EqualTo(pushes), $"{pushing} of the pair pushing");
        });
    }
}
