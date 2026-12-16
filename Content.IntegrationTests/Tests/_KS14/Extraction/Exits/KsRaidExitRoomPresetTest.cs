#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Generation.Exits;
using Content.Server.Procedural;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared.Procedural;
using NUnit.Framework;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Exits;

/// <summary>
///     Content: on the real themes' own presets and packs, the dungeon places every special room a raid asks for when
///         every conditional exit is a room (the worst case: the rooms are one 5x5 slot each, beside the power rooms'
///         own 5x5s). Skips a theme with no exit that is a room, and the module's themes without the module.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidLayoutSystem))]
public sealed class KsRaidExitRoomPresetTest : GameTest
{
    // Generation is time-sliced across ticks; a generous cap, not a tuned wait.
    private const int MaxTicksPerDungeon = 20000;

    private const int SeedCount = 12;

    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    [Test]
    public async Task EveryRoomAThemeAsksForIsPlacedOnItsRealPresets()
    {
        var themes = SProtoMan.EnumeratePrototypes<KsRaidThemePrototype>()
            .Where(theme => theme.Exits != null && theme.Exits.Kinds.Exists(kind => kind.Room != null))
            .ToList();
        if (themes.Count == 0)
            Assert.Ignore("No theme has an exit that is a room: the module is not here.");

        var missing = new List<string>();
        foreach (var theme in themes)
        {
            for (var seed = 1; seed <= SeedCount; seed++)
            {
                await Generate(theme, seed, missing);
            }
        }

        Assert.That(missing, Is.Empty, "every theme and seed has its rooms placed");
    }

    private async Task Generate(KsRaidThemePrototype theme, int seed, List<string> missing)
    {
        var layoutSystem = Server.System<KsRaidLayoutSystem>();
        var generationSystem = Server.System<KsRaidGenerationSystem>();
        var mapSystem = Server.System<MapSystem>();
        var random = new System.Random(seed);

        var roomKind = theme.Exits!.Kinds.First(kind => kind.Room != null).Prototype;
        var exits = Enumerable.Repeat(roomKind, KsRaidExitMixer.GetConditionalCount(theme.Exits, theme.ExtractionCount)).ToList();

        KsRaidSpecialRoomPlan? plan = null;
        string? failure = null;
        EntityUid mapUid = default;
        Task<List<Dungeon>>? task = null;
        await Server.WaitPost(() =>
        {
            Assert.That(layoutSystem.TryPlanSpecialRooms(theme, random, lastAttempt: false, exits, out plan, out failure), Is.True, failure);
            var config = generationSystem.GetDungeonConfig(theme, plan!.Requests);
            mapUid = mapSystem.CreateMap(out _, runMapInit: false);
            var grid = Server.EntMan.EnsureComponent<MapGridComponent>(mapUid);
            task = Server.System<DungeonSystem>().GenerateDungeonAsync(config, mapUid, grid, Vector2i.Zero, seed);
        });

        for (var ticks = 0; ticks < MaxTicksPerDungeon && !task!.IsCompleted; ticks++)
        {
            await Pair.RunTicksSync(1);
        }

        Assert.That(task!.IsCompleted, Is.True, $"{theme.ID} seed {seed}: generation did not finish in {MaxTicksPerDungeon} ticks");
        foreach (var dungeon in await task)
        {
            missing.AddRange(dungeon.KsMissingSpecialRooms.Select(room => $"{theme.ID} seed {seed}: {room} not placed"));
        }

        await Server.WaitPost(() => Server.EntMan.DeleteEntity(mapUid));
    }
}
