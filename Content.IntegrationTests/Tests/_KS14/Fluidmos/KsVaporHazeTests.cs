#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Fluidmos.Vapor;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Fluidmos;
using Content.Shared._KS14.Fluidmos.Vapor;
using Robust.Client.Console;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;
using GridEntity = Robust.Shared.GameObjects.Entity<Content.Shared.Atmos.Components.GridAtmosphereComponent, Content.Shared.Atmos.Components.GasTileOverlayComponent, Robust.Shared.Map.Components.MapGridComponent, Robust.Shared.GameObjects.TransformComponent>;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     Players near vapor in tile air see it as a haze, and are only sent what changed about it. What it looks like once drawn
///         can't be tested here; <see cref="KsVaporHazeMeshTests"/> has the triangles.
/// </summary>
[TestOf(typeof(Content.Server._KS14.Fluidmos.Vapor.KsVaporHazeSystem))]
public sealed class KsVaporHazeTests : KsTileVaporTestBase
{
    [TestPrototypes]
    private const string HazePrototypes = @"
- type: reagent
  id: KsVaporHazeTestRed
  name: reagent-name-water
  desc: reagent-desc-water
  physicalDesc: reagent-physical-desc-translucent
  color: '#FF0000'

- type: reagent
  id: KsVaporHazeTestBlue
  name: reagent-name-water
  desc: reagent-desc-water
  physicalDesc: reagent-physical-desc-translucent
  color: '#0000FF'
";

    private static readonly KsFluidReagentKey Red = new("KsVaporHazeTestRed", null);
    private static readonly KsFluidReagentKey Blue = new("KsVaporHazeTestBlue", null);

    private static readonly Vector2i Middle = new(2, 2);
    private static readonly Vector2 Far = new(500f, 500f);

    private EntityUid _viewerUid;

    private async Task<GridEntity> CreateSeenRoom(Vector2? viewerPosition = null)
    {
        // Pooled pairs send everything to everyone otherwise.
        await OverrideCVar(Side.Server, CVars.NetPVS, true);
        var room = await CreateRoom();
        await Pair.Server.WaitPost(() =>
        {
            _viewerUid = Pair.Server.EntMan.SpawnEntity(null, new MapCoordinates(viewerPosition ?? Vector2.Zero, room.Comp4.MapID));
            AttachViewer();
        });
        await RunHaze();
        await Pair.Client.WaitPost(() => Updates.Clear());
        return room;
    }

    private void AttachViewer()
    {
        Pair.Server.PlayerMan.SetAttachedEntity(Pair.Server.PlayerMan.Sessions.Single(), _viewerUid);
    }

    private List<KsVaporHazeUpdateEvent> Updates => Pair.Client.System<KsVaporHazeProbeSystem>().Updates;

    /// <summary>
    ///     Long enough for the haze to be looked at, sent, and have faded to what it is now.
    /// </summary>
    private async Task RunHaze()
    {
        var interval = Pair.Server.CfgMan.GetCVar(KsCCVars.AtmosVaporHazeInterval);
        await Pair.RunTicksSync((int)(interval * 5f * (float)Pair.Server.ResolveDependency<IGameTiming>().TickRate) + 10);
    }

    private float MolesOf(KsFluidReagentKey key, float units)
    {
        return units * Pair.Server.System<KsFluidmosPropertiesSystem>().GetMolesPerUnit(key.Prototype);
    }

    private async Task AddUnits(GridEntity room, Vector2i indices, KsFluidReagentKey key, float units, int cycles)
    {
        await Pair.Server.WaitPost(() =>
        {
            Add(room, indices, key, MolesOf(key, units));
            Cycle(room, cycles);
        });
    }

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

    [Test]
    public async Task OnlyPlayersNearHazeAreSentIt()
    {
        var room = await CreateSeenRoom(Far);
        await AddUnits(room, Middle, Red, 500f, 20);
        await RunHaze();
        await Pair.Client.WaitAssertion(() => Assert.That(Updates, Is.Empty, "A player nowhere near is sent haze."));

        var transformSystem = Pair.Server.System<SharedTransformSystem>();
        await Pair.Server.WaitPost(() => transformSystem.SetWorldPosition(_viewerUid, Vector2.Zero));
        await RunHaze();
        Assert.That((await Shown(room, Middle)).W, Is.GreaterThan(0f), "A player who walks up to settled haze doesn't see it.");

        await Pair.Server.WaitPost(() => transformSystem.SetWorldPosition(_viewerUid, Far));
        await RunHaze();
        await Pair.Client.WaitAssertion(() => Assert.That(Updates.Last().Removed, Is.Not.Empty, "Haze out of range is never taken away."));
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

    private async Task Reconnect()
    {
        var client = Pair.Client;
        await client.WaitPost(() => client.ResolveDependency<IClientConsoleHost>().ExecuteCommand("disconnect"));
        await Pair.RunTicksSync(5);
        client.SetConnectTarget(Pair.Server);
        await client.WaitPost(() => client.ResolveDependency<IClientNetManager>().ClientConnect(null!, 0, null!));
        await Pair.RunTicksSync(10);
        await Task.WhenAll(client.WaitIdleAsync(), Pair.Server.WaitIdleAsync());
        Assert.That(client.ResolveDependency<IClientNetManager>().IsConnected, Is.True, "The client did not reconnect.");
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
    }

    /// <summary>
    ///     A piece that splits off loses its air, as upstream has it (<see cref="KsTileVaporTests"/>), so what it had is gone,
    ///         and what gets into its new air is seen on it.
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
        using (Assert.EnterMultipleScope())
        {
            Assert.That((await Shown(room, gone)).W, Is.Zero, "The haze of tiles that split off stayed.");
            Assert.That((await Shown(piece, gone)).W, Is.Zero, "The piece shows haze it has no vapor for.");
        }

        await Pair.Server.WaitPost(() =>
        {
            Add(piece, gone, Blue, MolesOf(Blue, 500f));
            RunPassAlone(piece, 1);
        });
        await RunHaze();
        Assert.That((await Shown(piece, gone)).Z, Is.GreaterThan(0f), "The piece that split off never shows haze.");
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

    private IComponentState? GetReplayState(GridEntity room, GameTick fromTick)
    {
        var entityManager = Pair.Server.EntMan;
        var args = new ComponentGetState(null, fromTick);
        entityManager.EventBus.RaiseComponentEvent(room.Owner, entityManager.GetComponent<KsVaporHazeComponent>(room.Owner), ref args);
        return args.State;
    }
}
