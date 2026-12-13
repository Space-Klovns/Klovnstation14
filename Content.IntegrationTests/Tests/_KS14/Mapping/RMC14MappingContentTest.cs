#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Content.Client.Gameplay;
using Content.Client.Mapping;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Maps;
using Robust.Client.ResourceManagement;
using Robust.Client.State;
using Robust.Client.UserInterface;
using Robust.Shared.Console;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Mapping;

[TestFixture]
public sealed class RMC14MappingContentTest : GameTest
{
    private readonly ProtoId<ContentTileDefinition> _cementTile = "RMC14TileAsphaltCementVariants";

    [Test]
    public async Task MapsUsingOldTileIdsStillLoad()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var tile = SProtoMan.Index(_cementTile);
            var grid = SEntMan.GetComponent<MapGridComponent>(map.Grid);
            var maps = SEntMan.System<SharedMapSystem>();
            maps.SetTile(map.Grid, grid, Vector2i.Zero, new Tile(tile.TileId));

            var loader = SEntMan.System<MapLoaderSystem>();
            using var writer = new StringWriter();
            Assert.That(loader.TrySaveGrid(map.Grid, writer), Is.True);
            var saved = writer.ToString();
            Assert.That(saved, Does.Contain(_cementTile.Id));
            using var reader = new StringReader(saved.Replace(_cementTile.Id, "RMC14TileAsphaltCement1"));
            Assert.That(loader.TryLoadGrid(map.MapId, reader, "RMC14 old tile id", out var loaded), Is.True,
                "A saved grid using an old RMC14 cement tile ID should load through its alias");
            Assert.That(loaded, Is.Not.Null);
            Assert.That(maps.GetTileRef(loaded!.Value.Owner, loaded.Value.Comp, Vector2i.Zero).Tile.TypeId,
                Is.EqualTo(tile.TileId), "The old per-image tile ID did not resolve to the consolidated tile");
        });
    }

    [Test]
    public async Task VariantizeCommandChangesPlacedRMC14Tiles()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var tile = SProtoMan.Index(_cementTile);
            var grid = SEntMan.GetComponent<MapGridComponent>(map.Grid);
            var maps = SEntMan.System<SharedMapSystem>();
            var count = tile.Variants * 8;
            for (var index = 0; index < count; index++)
                maps.SetTile(map.Grid, grid, new Vector2i(index % tile.Variants, index / tile.Variants), new Tile(tile.TileId));

            Server.ResolveDependency<IConsoleHost>().ExecuteCommand($"variantize {SEntMan.GetNetEntity(map.Grid)}");

            var observed = new HashSet<byte>();
            for (var index = 0; index < count; index++)
            {
                var placed = maps.GetTileRef(map.Grid, grid, new Vector2i(index % tile.Variants, index / tile.Variants)).Tile;
                Assert.That(placed.TypeId, Is.EqualTo(tile.TileId));
                Assert.That(placed.Variant, Is.LessThan(tile.Variants));
                observed.Add(placed.Variant);
            }
            Assert.That(observed.Count, Is.GreaterThan(1), "variantize did not change any RMC14 cement variants");
        });
    }

    [Test]
    public async Task TileVariantTexturesLoadAndPlacementSelectsVariants()
    {
        await Client.WaitAssertion(() =>
        {
            var prototypes = Client.ResolveDependency<IPrototypeManager>();
            var resources = Client.ResolveDependency<IResourceCache>();
            var failures = new List<string>();
            var checkedTiles = 0;

            foreach (var tile in prototypes.EnumeratePrototypes<ContentTileDefinition>())
            {
                if (tile.Abstract || !tile.ID.StartsWith("RMC14Tile", StringComparison.Ordinal))
                    continue;

                checkedTiles++;
                if (tile.Sprite is not { } path)
                {
                    failures.Add($"{tile.ID}: no tile texture");
                    continue;
                }

                if (tile.PlacementVariants.Length != tile.Variants || tile.PlacementVariants.Any(weight => weight <= 0))
                    failures.Add($"{tile.ID}: invalid placement weights for {tile.Variants} variants");

                var texture = resources.GetResource<TextureResource>(path).Texture;
                if (texture.Size.X != 32 * tile.Variants || texture.Size.Y != 32)
                    failures.Add($"{tile.ID}: {texture.Size} does not match {tile.Variants} 32x32 variants");
            }

            Assert.That(checkedTiles, Is.GreaterThan(0), "No RMC14 tile prototypes were checked");
            Assert.That(failures, Is.Empty, string.Join("\n", failures));

            var cement = prototypes.Index(_cementTile);
            var random = new Random(147);
            var tileSystem = CEntMan.System<TileSystem>();
            var picked = new HashSet<byte>();
            for (var i = 0; i < cement.Variants * 16; i++)
                picked.Add(tileSystem.PickVariant(cement, random));

            Assert.That(cement.Variants, Is.GreaterThan(1), "Cement should combine multiple original textures");
            Assert.That(picked.Count, Is.GreaterThan(1), "Tile placement never selected a different cement variant");
            Assert.That(picked.All(variant => variant < cement.Variants), Is.True);
        });
    }

    [Test]
    public async Task RMC14AssetsAppearInTheirMappingGroups()
    {
        var client = Pair.Client;
        var states = client.ResolveDependency<IStateManager>();
        await client.WaitPost(() => states.RequestStateChange<MappingState>());
        await client.WaitRunTicks(30);

        await client.WaitPost(() =>
        {
            var ui = client.ResolveDependency<IUserInterfaceManager>();
            var screen = (MappingScreen) ui.ActiveScreen!;
            var entityRoots = screen.Entities.PrototypeList.Children.OfType<MappingSpawnButton>()
                .Select(button => button.Prototype).Where(proto => proto != null).ToArray();
            var folder = entityRoots.Single(proto => proto!.Name == Loc.GetString("rmc14-mapping-assets"))!;
            foreach (var group in new[] { "walls", "airlocks", "decor", "furniture" })
            {
                var child = folder.Children!.Single(proto => proto.Name == Loc.GetString($"rmc14-mapping-{group}"));
                Assert.That(child.Children, Is.Not.Empty, $"RMC14 {group} must contain placeable prototypes");
                var prototypes = PlaceableEntries(child).ToArray();
                Assert.That(prototypes, Is.Not.Empty);
                Assert.That(prototypes.All(proto => proto.Prototype!.ID.StartsWith("RMC14")), Is.True);
            }

            var tileRoot = screen.Tiles.PrototypeList.Children.OfType<MappingSpawnButton>()
                .Select(button => button.Prototype).Single(proto => proto?.Name == Loc.GetString("mapping-tiles"))!;
            var floor = FindFolder(tileRoot, Loc.GetString("rmc14-tile-base"));
            Assert.That(floor, Is.Not.Null, "RMC14 floor base must appear in the tile tree");
            Assert.That(floor!.Children, Is.Not.Empty);
            Assert.That(floor.Children!.All(proto => proto.Prototype?.ID.StartsWith("RMC14") == true), Is.True);
            states.RequestStateChange<GameplayState>();
        });
    }

    private static System.Collections.Generic.IEnumerable<MappingPrototype> PlaceableEntries(MappingPrototype node)
    {
        if (node.Prototype != null)
            yield return node;
        if (node.Children == null)
            yield break;
        foreach (var child in node.Children)
        foreach (var entry in PlaceableEntries(child))
            yield return entry;
    }

    private static MappingPrototype? FindFolder(MappingPrototype node, string name)
    {
        if (node.Name == name)
            return node;
        if (node.Children == null)
            return null;
        foreach (var child in node.Children)
        {
            var found = FindFolder(child, name);
            if (found != null)
                return found;
        }
        return null;
    }
}
