#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Minigames;
using Content.Server._KS14.Minigames.Deathmatch;
using Content.Server._KS14.Minigames.TemporaryBody;
using Content.Server.GameTicking;
using Content.Server.Ghost;
using Content.Server.Mind;
using Content.Shared._KS14.Minigames;
using Content.Shared.Ghost;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Minigames.Deathmatch;

/// <summary>Shared setup for the deathmatch tests: a real round, players that are ghosts, and a match started for them.</summary>
public abstract class KsDeathmatchTestBase : GameTest
{
    // A real round: lobbies can only be created while one runs.
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true, DummyTicker = false };

    // The shipped arena with a short time limit, so the limit can be run out.
    [TestPrototypes]
    private const string Prototypes = @"
- type: ksDeathmatchMap
  id: KsDeathmatchTestQuickMap
  name: ks-deathmatch-map-test-arena-name
  description: ks-deathmatch-map-test-arena-description
  mapPath: /Maps/_KS14/Minigames/Deathmatch/test_arena.yml
  maxPlayers: 6
  timeLimit: 2
  loadouts:
  - KsDeathmatchBrawler

- type: ksDeathmatchMap
  id: KsDeathmatchTestTinyMap
  name: ks-deathmatch-map-test-arena-name
  description: ks-deathmatch-map-test-arena-description
  mapPath: /Maps/_KS14/Minigames/Deathmatch/test_arena.yml
  minPlayers: 1
  maxPlayers: 1
  loadouts:
  - KsDeathmatchBrawler

- type: entity
  id: KsDeathmatchTestMob
  components:
  - type: MindContainer
  - type: MobState
";

    protected readonly ProtoId<KsMinigamePrototype> DeathmatchType = "KsDeathmatch";
    protected readonly ProtoId<Content.Shared._KS14.Minigames.Deathmatch.KsDeathmatchMapPrototype> Arena = "KsDeathmatchTestArena";
    protected readonly ProtoId<Content.Shared._KS14.Minigames.Deathmatch.KsDeathmatchMapPrototype> QuickArena = "KsDeathmatchTestQuickMap";
    protected readonly EntProtoId TestMob = "KsDeathmatchTestMob";

    protected KsMinigameLobbySystem Lobbies => SEntMan.System<KsMinigameLobbySystem>();
    protected KsDeathmatchSystem Deathmatch => SEntMan.System<KsDeathmatchSystem>();
    protected MindSystem Minds => SEntMan.System<MindSystem>();
    protected MobStateSystem MobStates => SEntMan.System<MobStateSystem>();

    /// <summary>One player: their mind, the ghost they were, and the body they came from if they were visiting.</summary>
    protected sealed record Fighter(ICommonSession Session, EntityUid Mind, EntityUid Ghost, EntityUid? Body, EntityCoordinates GhostCoordinates)
    {
        public Fighter(ICommonSession session, EntityUid mind, EntityUid ghost, EntityCoordinates coordinates)
            : this(session, mind, ghost, null, coordinates) { }
    }

    /// <summary>
    ///     Real session first, then dummies, each controlling a ghost. With <paramref name="visiting"/> they are ghosts
    ///         visiting from a dead body instead of observers.
    /// </summary>
    protected async Task<List<Fighter>> Fighters(int count, TestMapData map, bool visiting = false, bool canReturn = true)
    {
        var sessions = new List<ICommonSession> { Pair.Player! };
        sessions.AddRange(await Server.AddDummySessions(count - 1));

        var minds = new List<EntityUid>();
        var bodies = new List<EntityUid?>();
        await Server.WaitPost(() =>
        {
            foreach (var session in sessions)
            {
                var mind = Minds.CreateMind(session.UserId).Owner;
                minds.Add(mind);
                if (!visiting)
                {
                    bodies.Add(null);
                    continue;
                }

                var body = SEntMan.SpawnAtPosition(TestMob, map.GridCoords);
                MobStates.ChangeMobState(body, MobState.Alive);
                Minds.TransferTo(mind, body);
                bodies.Add(body);
            }
        });
        await Pair.RunTicksSync(3);

        var fighters = new List<Fighter>();
        await Server.WaitPost(() =>
        {
            for (var index = 0; index < sessions.Count; index++)
            {
                var ghost = visiting
                    ? MakeVisitingGhost(minds[index], bodies[index]!.Value, canReturn)
                    : MakeObserver(minds[index], map, index);
                var coordinates = SEntMan.GetComponent<TransformComponent>(ghost).Coordinates;
                fighters.Add(new Fighter(sessions[index], minds[index], ghost, bodies[index], coordinates));
            }
        });
        await Pair.RunTicksSync(3);
        return fighters;
    }

    private EntityUid MakeObserver(EntityUid mind, TestMapData map, int index)
    {
        var ghost = SEntMan.SpawnAtPosition(GameTicker.ObserverPrototypeName,
            map.GridCoords.Offset(new System.Numerics.Vector2(1.5f + index, 0.5f)));
        Minds.TransferTo(mind, ghost);
        return ghost;
    }

    private EntityUid MakeVisitingGhost(EntityUid mind, EntityUid body, bool canReturn)
    {
        MobStates.ChangeMobState(body, MobState.Dead);
        var ghost = SEntMan.System<GhostSystem>().SpawnGhost((mind, null), body, canReturn: true)!.Value;
        SEntMan.System<GhostSystem>().SetCanReturnToBody(new Entity<GhostComponent?>(ghost, null), canReturn);
        return ghost;
    }

    /// <summary>The first fighter hosts a lobby the others join, picks the arena and starts it.</summary>
    protected async Task<Entity<KsDeathmatchComponent>> StartMatch(
        List<Fighter> fighters,
        ProtoId<Content.Shared._KS14.Minigames.Deathmatch.KsDeathmatchMapPrototype>? arena = null,
        string?[]? loadouts = null)
    {
        Entity<KsDeathmatchComponent> match = default;
        await Server.WaitPost(() =>
        {
            var host = fighters[0].Session;
            Assert.That(Lobbies.Create(host, DeathmatchType, out var lobby), Is.Null, "the lobby is created");
            foreach (var fighter in fighters.Skip(1))
            {
                Assert.That(Lobbies.Join(fighter.Session, lobby.Comp.Id), Is.Null, "the player joins");
            }

            Assert.That(Lobbies.SetSetting(host, KsDeathmatchSystem.MapOption, arena ?? Arena), Is.Null, "the arena is chosen");
            for (var index = 0; loadouts != null && index < loadouts.Length; index++)
            {
                Assert.That(Lobbies.SetChoice(fighters[index].Session, KsDeathmatchSystem.LoadoutOption, loadouts[index]), Is.Null, "the loadout is chosen");
            }

            Assert.That(Lobbies.CanStart(lobby), Is.Null, "the lobby can start");
            Lobbies.BeginGame(lobby);
            match = (lobby.Owner, SEntMan.GetComponent<KsDeathmatchComponent>(lobby));
        });
        await Pair.RunTicksSync(3);
        return match;
    }

    protected EntityUid CloneOf(Fighter fighter)
    {
        return fighter.Session.AttachedEntity!.Value;
    }

    protected async Task Kill(params EntityUid[] bodies)
    {
        await Server.WaitPost(() =>
        {
            foreach (var body in bodies)
            {
                MobStates.ChangeMobState(body, MobState.Dead);
            }
        });
        await Pair.RunTicksSync(3);
    }

    protected KsMinigameLobbyComponent LobbyOf(EntityUid match) => SEntMan.GetComponent<KsMinigameLobbyComponent>(match);

    protected int EliminatedCount(Entity<KsDeathmatchComponent> match) => match.Comp.Players.Count(entry => entry.Eliminated);

    /// <summary>The player is back in <paramref name="fighter"/>'s ghost, where it was, with the mind as it was.</summary>
    protected void AssertGhostRestored(Fighter fighter, string state)
    {
        var mind = SEntMan.GetComponent<MindComponent>(fighter.Mind);
        var ghostCoordinates = SEntMan.GetComponent<TransformComponent>(fighter.Ghost).Coordinates;
        Assert.Multiple(() =>
        {
            Assert.That(SEntMan.Deleted(fighter.Ghost), Is.False, $"{state}: the ghost was kept");
            Assert.That(fighter.Session.AttachedEntity, Is.EqualTo(fighter.Ghost), $"{state}: the player is back in the ghost");
            Assert.That(mind.OwnedEntity, Is.EqualTo(fighter.Body ?? fighter.Ghost), $"{state}: the mind owns what it owned");
            Assert.That(mind.VisitingEntity, Is.EqualTo(fighter.Body == null ? null : fighter.Ghost), $"{state}: the mind visits what it visited");
            Assert.That(ghostCoordinates.EntityId, Is.EqualTo(fighter.GhostCoordinates.EntityId), $"{state}: the ghost is back on its parent");
            Assert.That(ghostCoordinates.Position, Is.EqualTo(fighter.GhostCoordinates.Position), $"{state}: the ghost is back where it was");
            Assert.That(SEntMan.HasComponent<KsParkedGhostComponent>(fighter.Ghost), Is.False, $"{state}: the ghost is no longer parked");
        });
    }

    protected async Task RunSeconds(double seconds)
    {
        var ticks = (int) (seconds * (float) Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().TickRate);
        await Pair.RunTicksSync(ticks);
    }
}
