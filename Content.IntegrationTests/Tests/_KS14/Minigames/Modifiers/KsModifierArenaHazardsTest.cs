#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.Server._KS14.Minigames;
using Content.Server._KS14.Minigames.Deathmatch;
using Content.Server._KS14.Minigames.Modifiers;
using Content.Server._KS14.Minigames.Modifiers.Effects;
using Content.Server.Explosion.EntitySystems;
using Content.Server.Ghost.Roles.Components;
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

/// <summary>The hazards that fall on or cover the arena: when the volleys start, what they carry, and where they may land.</summary>
[TestFixture]
[TestOf(typeof(KsModifierArenaHazardsSystem))]
public sealed class KsModifierArenaHazardsTest : KsDeathmatchModifierTestBase
{
    private readonly EntProtoId SpawnPoint = "KsDeathmatchSpawnPoint";
    private readonly EntProtoId Wall = "WallSolid";
    private const string LatticeTile = "Lattice";

    [Test]
    public async Task ShellingFirstVolleyAfterInterval()
    {
        const float interval = 2f;
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        var match = await StartMatchWith(fighters, (Shelling, interval));
        var arena = match.Comp.Arena!.Value;

        await Server.WaitAssertion(() =>
            Assert.That(PrototypeEntities(arena, MortarShell), Is.Empty, "no shell falls the moment the match starts"));

        await RunSeconds(interval + 0.5);

        await Server.WaitAssertion(() =>
            Assert.That(PrototypeEntities(arena, MortarShell), Is.Not.Empty, "the first volley falls one interval in"));
    }

    [Test]
    public async Task MonsterPodsCarryNoGhostRole()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        var match = await StartMatchWith(fighters, (MonsterPods, 1f));
        var arena = match.Comp.Arena!.Value;

        await RunSeconds(1.5);

        await Server.WaitAssertion(() =>
        {
            var mobs = PrototypeEntities(arena, GhostRoleMob);
            Assert.That(mobs, Is.Not.Empty, "a pod has dropped a mob");
            foreach (var mob in mobs)
            {
                Assert.That(SEntMan.HasComponent<GhostRoleComponent>(mob), Is.False, "no ghost can take the mob over");
                Assert.That(SEntMan.HasComponent<GhostTakeoverAvailableComponent>(mob), Is.False, "the takeover is gone too");
            }
        });
    }

    [Test]
    public async Task FreeTilesAreReachableFloor()
    {
        var testMap = await Pair.CreateTestMap();

        // A row: lattice at -1, floor 0 to 2 with the spawn at 0, a wall at 3, then floor 4 and 5 sealed behind it.
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var grid = testMap.Grid;
            for (var x = 0; x <= 5; x++)
                mapSystem.SetTile(grid.Owner, grid.Comp, new Vector2i(x, 0), testMap.Tile.Tile);

            var lattice = Server.ResolveDependency<ITileDefinitionManager>()[LatticeTile];
            mapSystem.SetTile(grid.Owner, grid.Comp, new Vector2i(-1, 0), new Tile(lattice.TileId));

            SEntMan.SpawnAtPosition(Wall, mapSystem.ToCenterCoordinates(grid.Owner, new Vector2i(3, 0), grid.Comp));
            SEntMan.SpawnAtPosition(SpawnPoint, mapSystem.ToCenterCoordinates(grid.Owner, new Vector2i(0, 0), grid.Comp));
        });

        await Server.WaitAssertion(() =>
        {
            var free = SEntMan.System<KsModifierArenaTilesSystem>().GetFreeTiles(testMap.MapUid)
                .Select(tile => tile.Indices)
                .OrderBy(tile => tile.X)
                .ToList();
            Assert.That(free, Is.EqualTo(new List<Vector2i> { new(0, 0), new(1, 0), new(2, 0) }),
                "only the floor reachable from the spawn is free: no lattice, wall or sealed room");
        });
    }
}
