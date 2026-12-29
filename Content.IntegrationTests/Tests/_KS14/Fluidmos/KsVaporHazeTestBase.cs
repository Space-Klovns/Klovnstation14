#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Atmos.HazeSight;
using Content.Client._KS14.Fluidmos.Vapor;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.Atmos.HazeEdges;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Fluidmos;
using Content.Shared._KS14.Fluidmos.Vapor;
using Robust.Client.Console;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;
using GridEntity = Robust.Shared.GameObjects.Entity<Content.Shared.Atmos.Components.GridAtmosphereComponent, Content.Shared.Atmos.Components.GasTileOverlayComponent, Robust.Shared.Map.Components.MapGridComponent, Robust.Shared.GameObjects.TransformComponent>;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     What tests of haze share: a player to see it, vapor in two colors, and time for it to get there.
/// </summary>
public abstract class KsVaporHazeTestBase : KsTileVaporTestBase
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

    protected static readonly KsFluidReagentKey Red = new("KsVaporHazeTestRed", null);
    protected static readonly KsFluidReagentKey Blue = new("KsVaporHazeTestBlue", null);

    protected static readonly Vector2i Middle = new(2, 2);

    protected EntityUid ViewerUid;

    protected async Task<GridEntity> CreateSeenRoom(Vector2? viewerPosition = null)
    {
        // The engine keeps what PVS last sent a player, and asserts on it if PVS was off in between, as it is from one test to
        //      the next. A player who just joined was sent nothing.
        await Reconnect();
        // Pooled pairs send everything to everyone otherwise.
        await OverrideCVar(Side.Server, CVars.NetPVS, true);
        var room = await CreateRoom();
        await Pair.Server.WaitPost(() =>
        {
            ViewerUid = Pair.Server.EntMan.SpawnEntity(null, new MapCoordinates(viewerPosition ?? Vector2.Zero, room.Comp4.MapID));
            AttachViewer();
        });
        await RunHaze();
        await Pair.Client.WaitPost(() => Updates.Clear());
        return room;
    }

    protected void AttachViewer()
    {
        Pair.Server.PlayerMan.SetAttachedEntity(Pair.Server.PlayerMan.Sessions.Single(), ViewerUid);
    }

    protected List<KsVaporHazeUpdateEvent> Updates => Pair.Client.System<KsVaporHazeProbeSystem>().Updates;

    /// <summary>
    ///     Long enough for the haze to be looked at, sent, and have faded to what it is now.
    /// </summary>
    protected async Task RunHaze()
    {
        var interval = Pair.Server.CfgMan.GetCVar(KsCCVars.AtmosVaporHazeInterval);
        await Pair.RunTicksSync((int)(interval * 5f * (float)Pair.Server.ResolveDependency<IGameTiming>().TickRate) + 10);
    }

    protected float MolesOf(KsFluidReagentKey key, float units)
    {
        return units * Pair.Server.System<KsFluidmosPropertiesSystem>().GetMolesPerUnit(key.Prototype);
    }

    protected async Task AddUnits(GridEntity room, Vector2i indices, KsFluidReagentKey key, float units, int cycles)
    {
        await Pair.Server.WaitPost(() =>
        {
            Add(room, indices, key, MolesOf(key, units));
            Cycle(room, cycles);
        });
    }

    /// <summary>
    ///     How thick haze is on the client, tiles away from the middle of the middle tile.
    /// </summary>
    /// <param name="eye">Whoever sees it, or null to see all there is.</param>
    protected Task<float> OpacityAt(GridEntity room, float distance, Vector2i direction, IEye? eye = null)
    {
        return OpacityAt(room, (Vector2)direction * distance, eye);
    }

    /// <param name="offset">Tiles from the middle of the middle tile.</param>
    protected async Task<float> OpacityAt(GridEntity room, Vector2 offset, IEye? eye)
    {
        var opacity = 0f;
        await Pair.Client.WaitPost(() =>
        {
            var gridUid = Pair.ToClientUid(room.Owner);
            var vertices = KsHazeTriangles.Build(
                Pair.Client.EntMan.GetComponent<KsVaporHazeFadeComponent>(gridUid).Chunks,
                Pair.Client.EntMan.GetComponentOrNull<KsHazeEdgesComponent>(gridUid)?.Chunks,
                sight: Pair.Client.System<KsHazeSightSystem>().Get(eye, gridUid));
            var point = MiddlePoint(offset);
            opacity = KsHazeTriangles.At(vertices, point.X, point.Y).W;
        });
        return opacity;
    }

    /// <returns>Where that is on the grid, off any line the triangles are cut along.</returns>
    protected static Vector2 MiddlePoint(Vector2 offset)
    {
        return Middle + new Vector2(0.51f, 0.52f) + offset;
    }

    protected EntityUid Spawn(GridEntity grid, EntProtoId prototype, Vector2i tile, Angle angle = default)
    {
        var entityManager = Pair.Server.EntMan;
        var uid = entityManager.SpawnEntity(prototype, new EntityCoordinates(grid.Owner, tile.X + 0.5f, tile.Y + 0.5f));
        entityManager.System<SharedTransformSystem>().SetLocalRotation(uid, angle);
        Assert.That(entityManager.GetComponent<TransformComponent>(uid).Anchored, $"{prototype} is not anchored.");
        return uid;
    }

    protected async Task Reconnect()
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
}
