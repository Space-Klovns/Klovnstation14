#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Fluidmos.Vapor;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Fluidmos;
using Content.Shared._KS14.Fluidmos.Vapor;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;
using SixLabors.ImageSharp.PixelFormats;
using Image = SixLabors.ImageSharp.Image;
using GridEntity = Robust.Shared.GameObjects.Entity<Content.Shared.Atmos.Components.GridAtmosphereComponent, Content.Shared.Atmos.Components.GasTileOverlayComponent, Robust.Shared.Map.Components.MapGridComponent, Robust.Shared.GameObjects.TransformComponent>;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     Players near vapor in tile air see it as a haze, and are only sent what changed about it. What it looks like once drawn
///         can't be tested here; <see cref="KsVaporHazeMeshTests"/> has the triangles.
/// </summary>
[TestOf(typeof(Content.Server._KS14.Fluidmos.Vapor.KsVaporHazeSystem))]
public sealed class KsVaporHazeTests : KsVaporHazeTestBase
{
    private static readonly Vector2 Far = new(500f, 500f);

    /// <summary>
    ///     A tile's haze as the client has it on screen: color in linear space, and thickness.
    /// </summary>
    private async Task<Vector4> Shown(GridEntity room, Vector2i indices)
    {
        var shown = Vector4.Zero;
        var gridNetEntity = Pair.Server.EntMan.GetNetEntity(room.Owner);
        await Pair.Client.WaitPost(() =>
        {
            if (!Pair.Client.EntMan.TryGetEntity(gridNetEntity, out var gridUid) || !Pair.Client.EntMan.TryGetComponent<KsVaporHazeFadeComponent>(gridUid, out var fadeComponent))
                return;

            var chunk = new KsVaporHazeChunk(KsVaporHazeChunk.GetIndex(indices));
            if (fadeComponent.Chunks.TryGetValue(chunk.Index, out var fade))
                shown = fade.Shown[chunk.GetTileIndex(indices)];
        });
        return shown;
    }

    [Test]
    public async Task HazeIsThickerWithMoreVaporAndTakesItsColors()
    {
        var room = await CreateSeenRoom();
        var half = Pair.Server.CfgMan.GetCVar(KsCCVars.AtmosVaporHazeHalfUnits) + Pair.Server.CfgMan.GetCVar(KsCCVars.AtmosVaporHazeMinimumUnits);

        // Without the pass spreading it, every tile keeps what it is given.
        await OverrideCVar(Side.Server, KsCCVars.AtmosTileVaporMinimumMoles, 1000f);
        var mixed = new Vector2i(0, 0);
        var plenty = new Vector2i(4, 4);
        var thin = new Vector2i(4, 0);
        await AddUnits(room, Middle, Red, half, 0);
        await AddUnits(room, plenty, Blue, half * 1000f, 0);
        await AddUnits(room, thin, Red, Pair.Server.CfgMan.GetCVar(KsCCVars.AtmosVaporHazeMinimumUnits) * 0.9f, 0);
        await AddUnits(room, mixed, Blue, half / 2f, 0);
        await AddUnits(room, mixed, Red, half / 2f, 1);
        await RunHaze();

        var red = await Shown(room, Middle);
        var blue = await Shown(room, plenty);
        var purple = await Shown(room, mixed);
        const float step = 1f / KsVaporHazeTile.Levels;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(red.W, Is.EqualTo(0.5f).Within(step), "Half-thick vapor is not half as thick as it gets.");
            Assert.That(blue.W, Is.EqualTo(1f).Within(step), "A lot of vapor is not at its thickest.");
            Assert.That((await Shown(room, thin)).W, Is.Zero, "Vapor too thin to see is seen.");
            Assert.That(red with { W = 0f }, Is.EqualTo(new Vector4(1f, 0f, 0f, 0f)), "Red vapor is not red.");
            Assert.That(blue with { W = 0f }, Is.EqualTo(new Vector4(0f, 0f, 1f, 0f)), "Blue vapor is not blue.");
            Assert.That(purple.W, Is.EqualTo(red.W).Within(step), "Two reagents count for less, or more, than one.");
            Assert.That(purple.X, Is.EqualTo(Color.FromSrgb(new Color(0.5f, 0f, 0f)).R).Within(0.05f), "Equal shares of red and blue are not mixed evenly.");
            Assert.That(purple.Z, Is.EqualTo(purple.X), "Equal shares of red and blue are not mixed evenly.");
        }
    }

    /// <summary>
    ///     It starts right above the minimum, and stays while the vapor hovers around that.
    /// </summary>
    [Test]
    public async Task HazeStartsAtTheMinimum()
    {
        var room = await CreateSeenRoom();
        var minimum = Pair.Server.CfgMan.GetCVar(KsCCVars.AtmosVaporHazeMinimumUnits);
        await OverrideCVar(Side.Server, KsCCVars.AtmosTileVaporMinimumMoles, 1000f);
        await AddUnits(room, Middle, Red, minimum * 1.05f, 1);
        await RunHaze();
        Assert.That((await Shown(room, Middle)).W, Is.GreaterThan(0f), "Vapor over the minimum isn't seen.");

        await Pair.Client.WaitPost(() => Updates.Clear());
        await SetUnits(minimum * 0.95f);
        await Pair.Client.WaitAssertion(() => Assert.That(Updates, Is.Empty, "Vapor hovering around the minimum is sent as it does."));

        await SetUnits(minimum * 0.5f);
        Assert.That((await Shown(room, Middle)).W, Is.Zero, "Haze stays below the minimum.");

        async Task SetUnits(float units)
        {
            await Pair.Server.WaitPost(() => Air(room, Middle).Fluid!.SetAmount(Red, new KsFluidAmount(0f, 0f, MolesOf(Red, units))));
            await RunHaze();
        }
    }

    /// <summary>
    ///     Haze is only worked out again where the vapor changed, which this doesn't.
    /// </summary>
    [Test]
    public async Task SettledHazeFollowsItsCvars()
    {
        var room = await CreateSeenRoom();
        var half = Pair.Server.CfgMan.GetCVar(KsCCVars.AtmosVaporHazeHalfUnits);
        await OverrideCVar(Side.Server, KsCCVars.AtmosTileVaporMinimumMoles, 1000f);
        await AddUnits(room, Middle, Red, half, 1);
        await RunHaze();
        var before = (await Shown(room, Middle)).W;
        await OverrideCVar(Side.Server, KsCCVars.AtmosVaporHazeHalfUnits, half * 10f);
        await RunHaze();
        Assert.That((await Shown(room, Middle)).W, Is.LessThan(before / 2f), "Haze that is there keeps the thickness it had.");
    }

    /// <summary>
    ///     The cvars are read by both sides, and a mistyped one must not stop either.
    /// </summary>
    [Test]
    public async Task NumbersThatAreNoneAreNotTaken([Values(float.NaN, float.PositiveInfinity)] float value)
    {
        var room = await CreateSeenRoom();
        await OverrideCVar(Side.Server, KsCCVars.AtmosVaporHazeMaximumOpacity, value);
        await OverrideCVar(Side.Server, KsCCVars.AtmosVaporHazeMinimumUnits, value);
        await OverrideCVar(Side.Server, KsCCVars.AtmosVaporHazeHalfUnits, value);
        var interval = Pair.Server.CfgMan.GetCVar(KsCCVars.AtmosVaporHazeInterval);
        await Pair.Server.WaitPost(() => Pair.Server.CfgMan.SetCVar(KsCCVars.AtmosVaporHazeInterval, value));
        await Pair.RunTicksSync(5);
        await AddUnits(room, Middle, Red, 500f, 20);
        await Pair.RunTicksSync((int)(KsCCVars.AtmosVaporHazeInterval.DefaultValue * 5f * (float)Pair.Server.ResolveDependency<IGameTiming>().TickRate) + 10);
        var shown = await Shown(room, Middle);
        await Pair.Server.WaitPost(() => Pair.Server.CfgMan.SetCVar(KsCCVars.AtmosVaporHazeInterval, interval));

        Assert.That(shown.W, Is.InRange(0.01f, 1f), "A cvar set to no number at all takes the haze away.");
        await Pair.Client.WaitAssertion(() => Assert.That(Pair.Client.System<Content.Client._KS14.Fluidmos.Vapor.KsVaporHazeSystem>().MaximumOpacity,
            Is.EqualTo(KsCCVars.AtmosVaporHazeMaximumOpacity.DefaultValue), "The client draws with a number that is none."));
    }

    [Test]
    public async Task AShorterIntervalDoesNotWaitForALongerOne()
    {
        var interval = Pair.Server.CfgMan.GetCVar(KsCCVars.AtmosVaporHazeInterval);
        var room = await CreateSeenRoom();
        await OverrideCVar(Side.Server, KsCCVars.AtmosVaporHazeInterval, 60f);
        await RunSeconds(interval * 3f);
        await AddUnits(room, Middle, Red, 500f, 20);
        await RunSeconds(interval * 3f);
        Assert.That((await Shown(room, Middle)).W, Is.Zero, "The long interval never began, so this shows nothing.");

        await OverrideCVar(Side.Server, KsCCVars.AtmosVaporHazeInterval, interval);
        await RunHaze();
        Assert.That((await Shown(room, Middle)).W, Is.GreaterThan(0f), "The shorter interval waits for the longer one to end.");
    }

    /// <summary>
    ///     A mistake in the settings next to it only shows once it is drawn, which no test does.
    /// </summary>
    [Test]
    public async Task TheNoiseInHazeLoads()
    {
        await Pair.Client.WaitAssertion(() =>
        {
            Assert.That(Pair.Client.ResolveDependency<IResourceCache>().TryGetResource<TextureResource>(KsVaporHazeOverlay.NoisePath, out _), Is.True);
        });
    }

    /// <summary>
    ///     The shader takes both layers to be a half on average. If they aren't, uneven haze is thicker or thinner as a whole.
    /// </summary>
    [Test]
    public async Task TheNoiseInHazeIsAHalfOnAverage()
    {
        await Pair.Client.WaitAssertion(() =>
        {
            using var stream = Pair.Client.ResolveDependency<IResourceManager>().ContentFileRead(KsVaporHazeOverlay.NoisePath);
            using var image = Image.Load<Rgba32>(stream);
            var wide = 0f;
            var narrow = 0f;
            for (var y = 0; y < image.Height; y++)
            {
                for (var x = 0; x < image.Width; x++)
                {
                    wide += image[x, y].R / 255f;
                    narrow += image[x, y].G / 255f;
                }
            }

            var pixels = image.Width * image.Height;
            using (Assert.EnterMultipleScope())
            {
                Assert.That(wide / pixels, Is.EqualTo(0.5f).Within(0.01f));
                Assert.That(narrow / pixels, Is.EqualTo(0.5f).Within(0.01f));
            }
        });
    }

    [Test]
    public async Task PatchesInHazeDriftUnlessTheGameIsPaused()
    {
        await Pair.Client.WaitAssertion(() =>
        {
            var hazeSystem = Pair.Client.System<KsVaporHazeSystem>();
            var gameTiming = Pair.Client.ResolveDependency<IGameTiming>();
            var paused = gameTiming.Paused;
            gameTiming.Paused = true;
            var before = hazeSystem.Drift;
            hazeSystem.FrameUpdate(1f);
            Assert.That(hazeSystem.Drift, Is.EqualTo(before), "Patches move while the game is paused.");

            gameTiming.Paused = false;
            hazeSystem.FrameUpdate(1f);
            Assert.That(hazeSystem.Drift, Is.Not.EqualTo(before), "Patches don't move.");

            // They repeat after one, so nothing is seen of it starting over; anything past that is a jump sooner or later.
            hazeSystem.FrameUpdate(100000f);
            Assert.That(hazeSystem.Drift, Is.InRange(0f, 1f));
            gameTiming.Paused = paused;
        });
    }

    /// <summary>
    ///     Overlays of one depth are drawn in no set order, and would swap from one start of the game to the next.
    /// </summary>
    [Test]
    public async Task HazeHasItsDepthToItself()
    {
        await Pair.Client.WaitAssertion(() =>
        {
            var overlays = Pair.Client.ResolveDependency<IOverlayManager>().AllOverlays.ToList();
            var haze = overlays.OfType<KsVaporHazeOverlay>().Single();
            var others = overlays.Where(overlay => overlay != haze && overlay.ZIndex == haze.ZIndex && (overlay.Space & haze.Space) != 0);
            Assert.That(others, Is.Empty, "Another overlay is drawn at the haze's depth.");
        });
    }

    [Test]
    public async Task OnlyPlayersNearHazeAreSentIt()
    {
        var room = await CreateSeenRoom(Far);
        await AddUnits(room, Middle, Red, 500f, 20);
        await RunHaze();
        await Pair.Client.WaitAssertion(() => Assert.That(Updates, Is.Empty, "A player nowhere near is sent haze."));

        var transformSystem = Pair.Server.System<SharedTransformSystem>();
        await Pair.Server.WaitPost(() => transformSystem.SetWorldPosition(ViewerUid, Vector2.Zero));
        await RunHaze();
        Assert.That((await Shown(room, Middle)).W, Is.GreaterThan(0f), "A player who walks up to settled haze doesn't see it.");

        await Pair.Server.WaitPost(() => transformSystem.SetWorldPosition(ViewerUid, Far));
        await RunHaze();
        await Pair.Client.WaitAssertion(() => Assert.That(Pair.Client.EntMan.GetComponent<KsVaporHazeComponent>(Pair.ToClientUid(room.Owner)).Chunks, Is.Empty,
            "The client keeps haze that is out of range."));
    }

    [Test]
    public async Task APlayerWhoJoinsLateSeesSettledHaze()
    {
        var room = await CreateSeenRoom();
        await AddUnits(room, Middle, Red, 500f, 300);
        await RunHaze();
        await Reconnect();
        await Pair.Client.WaitAssertion(() => Assert.That(Updates, Is.Empty, "The client was sent haze before it had a body, so this shows nothing."));

        await Pair.Server.WaitPost(AttachViewer);
        await RunHaze();
        Assert.That((await Shown(room, Middle)).W, Is.GreaterThan(0f), "A player who joined after the haze settled doesn't see it.");
    }

    [Test]
    public async Task SettledHazeSendsNothing()
    {
        var room = await CreateSeenRoom();
        await AddUnits(room, Middle, Red, 500f, 300);
        await RunHaze();
        await Pair.Server.WaitAssertion(() => Assert.That(Awake(room), Is.Zero, "The vapor never settled, so this shows nothing."));
        await Pair.Client.WaitPost(() => Updates.Clear());

        for (var i = 0; i < 3; i++)
        {
            await Pair.Server.WaitPost(() => Cycle(room, 5));
            await RunHaze();
        }

        await Pair.Client.WaitAssertion(() => Assert.That(Updates, Is.Empty, "Haze that doesn't change is sent again."));

        await AddUnits(room, Middle, Blue, 500f, 1);
        await RunHaze();
        await Pair.Client.WaitAssertion(() => Assert.That(Updates, Is.Not.Empty, "Haze that changes is not sent."));
    }

    /// <summary>
    ///     Whoever empties a settled tile need not wake anything.
    /// </summary>
    [Test]
    public async Task ClearedHazeDisappears([Values] bool killed)
    {
        var room = await CreateSeenRoom();
        await AddUnits(room, Middle, Red, 500f, 300);
        await RunHaze();
        Assert.That((await Shown(room, Middle)).W, Is.GreaterThan(0f), "There was no haze to clear.");

        if (killed)
        {
            await OverrideCVar(Side.Server, KsCCVars.AtmosTileVapor, false);
        }
        else
        {
            await Pair.Server.WaitPost(() =>
            {
                foreach (var tile in room.Comp1.Tiles.Values)
                {
                    if (tile.Air is { Immutable: false } air)
                        air.Fluid = null;
                }
            });
        }

        await RunHaze();
        await Pair.Client.WaitAssertion(() =>
        {
            var gridUid = Pair.ToClientUid(room.Owner);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(Pair.Client.EntMan.GetComponent<KsVaporHazeComponent>(gridUid).Chunks, Is.Empty, "The client keeps haze that is gone.");
                Assert.That(Pair.Client.EntMan.GetComponent<KsVaporHazeFadeComponent>(gridUid).Chunks, Is.Empty, "Haze that is gone never finishes fading.");
            }
        });

        if (!killed)
            return;

        await OverrideCVar(Side.Server, KsCCVars.AtmosTileVapor, true);
        await Pair.Server.WaitPost(() => Cycle(room, 1));
        await RunHaze();
        Assert.That((await Shown(room, Middle)).W, Is.GreaterThan(0f), "Settled vapor stays invisible once vapor is switched back on.");
    }

    [Test]
    public async Task DryGridSendsNothing()
    {
        var room = await CreateSeenRoom();
        await Pair.Server.WaitPost(() =>
        {
            Air(room, Middle).Temperature = 400f;
            Cycle(room, 20);
        });
        await RunHaze();
        await Pair.Client.WaitAssertion(() => Assert.That(Updates, Is.Empty, "A grid without vapor sends haze."));
        await Pair.Server.WaitAssertion(() =>
            Assert.That(Pair.Server.EntMan.HasComponent<KsVaporHazeComponent>(room.Owner), Is.False, "A grid without vapor has haze."));

        await AddUnits(room, Middle, Red, 500f, 1);
        await RunHaze();
        await Pair.Client.WaitAssertion(() => Assert.That(Updates, Is.Not.Empty, "Haze that is there isn't seen to be sent, so this shows nothing."));
    }

    /// <summary>
    ///     A piece that splits off takes its vapor along, so its haze goes with it, and what is added to it is seen on it too.
    /// </summary>
    [Test]
    public async Task HazeStaysRightWhenAGridSplits()
    {
        var room = await CreateSeenRoom();
        await AddUnits(room, Middle, Red, 500f, 300);
        await RunHaze();

        GridEntity piece = default;
        await Pair.Server.WaitAssertion(() =>
        {
            for (var x = -1; x <= RoomSize; x++)
            {
                Maps.SetTile((room.Owner, room.Comp3), Middle with { X = x }, Tile.Empty);
            }

            var pieceUid = Maps.GetAllGrids(room.Comp4.MapID).Select(grid => grid.Owner).FirstOrDefault(gridUid => gridUid != room.Owner);
            Assert.That(pieceUid.IsValid(), "The grid never split, so this shows nothing.");
            piece = Resolve(pieceUid);
            Atmosphere.SetAtmosphereSimulation((pieceUid, piece.Comp1), false);
            Cycle(room, 2);
            Cycle(piece, 2);
        });

        var gone = new Vector2i(2, 4);
        if (!Maps.GetTileRef(room.Owner, room.Comp3, gone).Tile.IsEmpty)
            gone = new Vector2i(2, 0);

        await RunHaze();
        var brought = await Shown(piece, gone);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((await Shown(room, gone)).W, Is.Zero, "The haze of tiles that split off stayed.");
            Assert.That(brought.W, Is.GreaterThan(0f), "The piece doesn't show the vapor it brought along.");
            Assert.That(brought.Z, Is.Zero, "precondition: nothing blue on the piece yet");
        }

        await Pair.Server.WaitPost(() =>
        {
            Add(piece, gone, Blue, MolesOf(Blue, 500f));
            RunPassAlone(piece, 1);
        });
        await RunHaze();
        Assert.That((await Shown(piece, gone)).Z, Is.GreaterThan(0f), "The piece that split off doesn't show what is added to it.");
    }

    /// <summary>
    ///     Replays have no messages, only states: all of it at first, then what changed.
    /// </summary>
    [Test]
    public async Task ReplaysHaveHazeInTheirStates()
    {
        var room = await CreateSeenRoom();
        await AddUnits(room, Middle, Red, 500f, 300);
        await RunHaze();

        KsVaporHazeState? full = null;
        GameTick fullTick = default;
        await Pair.Server.WaitAssertion(() =>
        {
            fullTick = Pair.Server.ResolveDependency<IGameTiming>().CurTick;
            full = GetReplayState(room, GameTick.Zero) as KsVaporHazeState;
            Assert.That(full?.Chunks, Is.Not.Empty, "A replay starts without the haze there is.");
            var unchanged = GetReplayState(room, fullTick) as KsVaporHazeDeltaState;
            Assert.That(unchanged?.Modified, Is.Empty, "A replay records haze that didn't change.");

            foreach (var tile in room.Comp1.Tiles.Values)
            {
                if (tile.Air is { Immutable: false } air)
                    air.Fluid = null;
            }
        });
        await RunHaze();
        await Pair.Server.WaitAssertion(() =>
        {
            var delta = (KsVaporHazeDeltaState)GetReplayState(room, fullTick)!;
            Assert.That(delta.CreateNewFullState(full!).Chunks, Is.Empty, "Haze that cleared stays in a replay.");
        });
    }

    /// <summary>
    ///     Watching one: the client has nothing but those states.
    /// </summary>
    [Test]
    public async Task WatchingAReplayShowsTheHazeOfItsStates()
    {
        var gone = new Vector2i(0, 0);
        var stays = new Vector2i(1, 0);
        var changes = new Vector2i(2, 0);
        EntityUid gridUid = default;
        await Pair.Client.WaitPost(() =>
        {
            gridUid = Pair.Client.EntMan.SpawnEntity(null, MapCoordinates.Nullspace);
            Pair.Client.EntMan.AddComponent<KsVaporHazeComponent>(gridUid);
            Apply(new KsVaporHazeState(new[] { gone, stays, changes }.ToDictionary(index => index, index => MakeChunk(index, Color.Red))));
        });
        await RunHaze();
        await AssertShown((gone, Color.Red), (stays, Color.Red), (changes, Color.Red));

        await Pair.Client.WaitPost(() => Apply(new KsVaporHazeDeltaState(new() { [changes] = MakeChunk(changes, Color.Blue) }, [stays, changes])));
        await RunHaze();
        await AssertShown((stays, Color.Red), (changes, Color.Blue));

        // Going back in one starts from a full state again.
        await Pair.Client.WaitPost(() => Apply(new KsVaporHazeState(new() { [gone] = MakeChunk(gone, Color.Red) })));
        await RunHaze();
        await AssertShown((gone, Color.Red));
        await Pair.Client.WaitPost(() => Pair.Client.EntMan.DeleteEntity(gridUid));

        void Apply(ComponentState state)
        {
            var args = new ComponentHandleState(state, null);
            Pair.Client.EntMan.EventBus.RaiseComponentEvent(gridUid, Pair.Client.EntMan.GetComponent<KsVaporHazeComponent>(gridUid), ref args);
        }

        async Task AssertShown(params (Vector2i Index, Color Color)[] expected)
        {
            await Pair.Client.WaitAssertion(() => Assert.That(
                Pair.Client.EntMan.GetComponentOrNull<KsVaporHazeFadeComponent>(gridUid)?.Chunks.Select(pair => (pair.Key, new Color(pair.Value.Shown[0] with { W = 1f }))) ?? [],
                Is.EquivalentTo(expected), "A replay's haze is not the haze on screen."));
        }

        static KsVaporHazeChunk MakeChunk(Vector2i index, Color color)
        {
            var chunk = new KsVaporHazeChunk(index);
            chunk.Tiles[0] = default(KsVaporHazeTile).ChangeTo(color, 1f);
            return chunk;
        }
    }

    private IComponentState? GetReplayState(GridEntity room, GameTick fromTick)
    {
        var entityManager = Pair.Server.EntMan;
        var args = new ComponentGetState(null, fromTick);
        entityManager.EventBus.RaiseComponentEvent(room.Owner, entityManager.GetComponent<KsVaporHazeComponent>(room.Owner), ref args);
        return args.State;
    }
}
