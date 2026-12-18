#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.Server._KS14.Minigames;
using Content.Server._KS14.Minigames.Deathmatch;
using Content.Server._KS14.Minigames.Modifiers;
using Content.Server._KS14.Minigames.Modifiers.Effects;
using Content.Server.Explosion.EntitySystems;
using Content.Shared.Explosion;
using Content.IntegrationTests.Tests._KS14.Minigames.Deathmatch;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.Minigames.Deathmatch;
using Content.Shared._KS14.Minigames.Modifiers;
using Content.Shared._KS14.Minigames.Modifiers.Effects;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Ranged.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Minigames.Modifiers;

/// <summary>
///     Modifiers through a real deathmatch: the components reach every clone and the arena, and stop when the match ends.
/// </summary>
[TestFixture]
[TestOf(typeof(KsMinigameModifierSystem))]
public sealed class KsDeathmatchModifierTest : KsDeathmatchModifierTestBase
{
    [Test]
    public async Task PlayerComponentsReachEveryClone()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        await StartMatchWith(fighters, (Speed, 1.5f));

        await Server.WaitAssertion(() =>
        {
            foreach (var fighter in fighters)
            {
                var clone = CloneOf(fighter);
                Assert.That(SEntMan.HasComponent<KsModifierSpeedComponent>(clone), Is.True, "the speed component reaches the clone");
                var movement = SEntMan.GetComponent<MovementSpeedModifierComponent>(clone);
                Assert.That(movement.CurrentSprintSpeed, Is.EqualTo(movement.BaseSprintSpeed * 1.5f).Within(0.001f),
                    "the sprint speed is the base scaled by 1.5");
            }
        });
    }

    [Test]
    public async Task ArenaComponentsReachArena()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        var match = await StartMatchWith(fighters, (Minefield, 100f));
        var arena = match.Comp.Arena!.Value;

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsModifierMinefieldComponent>(arena), Is.True, "the minefield component reaches the arena");

            var mines = PrototypeEntities(arena, LandMine);
            Assert.That(mines.Count, Is.GreaterThan(0), "a 100% minefield lays mines");

            var spawnTiles = SpawnTiles(arena);
            foreach (var mine in mines)
            {
                var tile = TileOf(mine);
                Assert.That(IsNearSpawn(tile, spawnTiles), Is.False, "no mine sits within one tile of a spawn point");
                Assert.That(IsOnTileCentre(mine), Is.True, "the mine sits on its tile's centre");
            }
        });
    }

    [Test]
    public async Task AnyLoadoutOffersEveryLoadout()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);

        EntityUid lobbyUid = default;
        await Server.WaitPost(() =>
        {
            var host = fighters[0].Session;
            Assert.That(Lobbies.Create(host, DeathmatchType, out var lobby), Is.Null);
            Assert.That(Lobbies.Join(fighters[1].Session, lobby.Comp.Id), Is.Null);
            Assert.That(Lobbies.SetSetting(host, KsDeathmatchSystem.MapOption, QuickArena), Is.Null);
            lobbyUid = lobby.Owner;
        });

        var all = await OnServer(() => SProtoMan.EnumeratePrototypes<KsDeathmatchLoadoutPrototype>().Select(loadout => loadout.ID).OrderBy(id => id).ToHashSet());
        var without = await OnServer(() => LoadoutChoices(lobbyUid));
        Assert.That(without, Is.Not.EqualTo(all), "the arena does not offer every loadout by default");

        await Server.WaitPost(() =>
        {
            var lobby = (lobbyUid, SEntMan.GetComponent<KsMinigameLobbyComponent>(lobbyUid));
            Assert.That(Modifiers.SetModifier(lobby, AnyLoadout, true, 1f), Is.Null);
        });

        var with = await OnServer(() => LoadoutChoices(lobbyUid));
        Assert.That(with, Is.EqualTo(all), "Any Loadout offers every loadout");
    }

    [Test]
    public async Task ProtectedArenaStopsExplosions()
    {
        // Protected arena is on by default: the blast must leave every tile as it was.
        Assert.That(await TilesChangedByBlast(protectedArena: true), Is.False, "a protected arena breaks no tile");
    }

    [Test]
    public async Task UnprotectedArenaBreaksTiles()
    {
        // The control: the same blast on the same map does break tiles once protection is off.
        Assert.That(await TilesChangedByBlast(protectedArena: false), Is.True, "an unprotected arena's tiles break");
    }

    /// <summary>Starts a match with the arena protected or not, explodes a bomb on a free tile, and says whether any floor tile changed.</summary>
    private async Task<bool> TilesChangedByBlast(bool protectedArena)
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        (string, string)[] settings = protectedArena
            ? []
            : [(KsDeathmatchSystem.ProtectedArenaOption, KsDeathmatchSystem.ProtectedArenaOff)];
        var match = await StartMatchWith(fighters, settings);
        var arena = match.Comp.Arena!.Value;

        var before = await OnServer(() => FloorTileTypeIds(arena));
        Assert.That(before.Count, Is.GreaterThan(0), "the arena has floor tiles");

        await Server.WaitPost(() =>
        {
            var tiles = SEntMan.System<KsModifierArenaTilesSystem>();
            Assert.That(tiles.TryPickFreeTile(arena, out var coordinates), Is.True, "there is a free tile to bomb");
            SEntMan.System<ExplosionSystem>().QueueExplosion(SEntMan.System<SharedTransformSystem>().ToMapCoordinates(coordinates),
                MicroBomb, 120f, 5f, 30f, null);
        });
        await Pair.RunTicksSync(20);

        return await OnServer(() => !FloorTileTypeIds(arena).SequenceEqual(before));
    }

    [Test]
    public async Task HazardsStopAtMatchEnd()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        var match = await StartMatchWith(fighters, (Teleports, 1f), (MonsterPods, 1f));
        var winner = CloneOf(fighters[0]);

        await Kill(CloneOf(fighters[1]));
        Assert.That(LobbyOf(match).Phase, Is.EqualTo(KsMinigamePhase.Ending), "the match has ended");

        var before = await OnServer(() => SEntMan.GetComponent<TransformComponent>(winner).Coordinates);
        var podsBefore = await OnServer(() => PrototypeEntities(match.Comp.Arena!.Value, GhostRoleMob).Count);

        // Most of the end delay, well past both one-second intervals (teleports jitter to at most one and a half).
        var endDelay = await OnServer(() => SProtoMan.Index(DeathmatchType).EndDelay);
        await RunSeconds(endDelay.TotalSeconds * 0.8);

        await Server.WaitAssertion(() =>
        {
            Assert.That(LobbyOf(match).Phase, Is.EqualTo(KsMinigamePhase.Ending), "still in the end delay");
            Assert.That(SEntMan.GetComponent<TransformComponent>(winner).Coordinates, Is.EqualTo(before), "the winner is not teleported");
            Assert.That(PrototypeEntities(match.Comp.Arena!.Value, GhostRoleMob).Count, Is.EqualTo(podsBefore), "no more pods fall");
        });
    }

    private HashSet<string> LoadoutChoices(EntityUid lobbyUid)
    {
        var lobby = (lobbyUid, SEntMan.GetComponent<KsMinigameLobbyComponent>(lobbyUid));
        var options = Options.GetOptions(lobby);
        var loadout = options.Find(option => option.Id == KsDeathmatchSystem.LoadoutOption)!;
        return loadout.Choices.Select(choice => choice.Value).OrderBy(value => value).ToHashSet();
    }

    private static readonly ProtoId<KsMinigameModifierPrototype> AnyLoadout = "KsModifierAnyLoadout";
    private static readonly ProtoId<ExplosionPrototype> MicroBomb = "MicroBomb";
}
