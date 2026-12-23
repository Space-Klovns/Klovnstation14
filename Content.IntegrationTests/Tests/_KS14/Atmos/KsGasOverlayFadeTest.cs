using System.Collections.Generic;
using Content.Client.Atmos.EntitySystems;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using static Content.Shared.Atmos.EntitySystems.SharedGasTileOverlaySystem;

namespace Content.IntegrationTests.Tests._KS14.Atmos;

/// <summary>
///     The client's blend between gas overlay updates.
/// </summary>
[TestFixture]
public sealed class KsGasOverlayFadeTest : GameTest
{
    private const int Size = SharedGasTileOverlaySystem.ChunkSize;

    private static GasOverlayChunk Chunk(int gasCount, byte fire, byte opacity, float temperature)
    {
        var chunk = new GasOverlayChunk(Vector2i.Zero);
        var opacities = new byte[gasCount];
        opacities[0] = opacity;
#pragma warning disable RA0002
        chunk.TileData[0] = new GasOverlayData(fire, opacities, new ThermalByte(temperature));
#pragma warning restore RA0002
        return chunk;
    }

    [Test]
    public async Task BlendsBetweenUpdates()
    {
        await Client.WaitAssertion(() =>
        {
            var system = CEntMan.System<GasTileOverlaySystem>();
            var timing = Client.ResolveDependency<IGameTiming>();
            var gasCount = system.VisibleGasId.Length;
            var chunks = new Dictionary<Vector2i, GasOverlayChunk>();

            void Receive(GasOverlayChunk chunk)
            {
                system.KsBeginFade(chunks, chunk);
                chunks[chunk.Index] = chunk;
            }

            var first = Chunk(gasCount, 1, 200, 400f);
            Receive(first);
            Assert.That(system.KsGetFade(first), Is.Null, "a chunk seen for the first time faded in from nothing");

            var same = Chunk(gasCount, 1, 200, 400f);
            Receive(same);
            Assert.That(system.KsGetFade(same), Is.Null, "an unchanged chunk started a blend");

            var next = Chunk(gasCount, 0, 100, 800f);
            Receive(next);
            var fade = system.KsGetFade(next);
            Assert.That(fade, Is.Not.Null, "a changed chunk did not blend");
            Assert.That(fade!.FromFire(0), Is.EqualTo(1), "the vanishing fire was forgotten");
            Assert.That(fade.Opacity(0, 0, 100), Is.EqualTo(200), "the blend did not start at the old opacity");

            var wasPaused = timing.Paused;
            timing.Paused = true;
            system.FrameUpdate(fade.Duration);
            Assert.That(system.KsGetFade(next), Is.Not.Null, "the blend advanced while paused");
            Assert.That(fade.Progress, Is.Zero, "the blend advanced while paused");
            timing.Paused = wasPaused;

            system.FrameUpdate(fade.Duration / 2f);
            Assert.That(fade.Opacity(0, 0, 100), Is.EqualTo(150), "opacity is not halfway");
            Assert.That(fade.Temperature(0, new ThermalByte(800f)), Is.EqualTo(new ThermalByte(600f)), "temperature is not halfway");

            // An update that arrives early carries on from what is on screen.
            var early = Chunk(gasCount, 0, 0, 800f);
            Receive(early);
            var restarted = system.KsGetFade(early);
            Assert.That(restarted, Is.Not.Null);
            Assert.That(restarted!.Opacity(0, 0, 0), Is.EqualTo(150), "an early update jumped");
            Assert.That(system.KsGetFade(next), Is.Null, "the replaced chunk kept its blend");

            system.FrameUpdate(restarted.Duration);
            Assert.That(system.KsGetFade(early), Is.Null, "a finished blend was kept");

            // Data that is removed from a tile still fades out.
            var full = Chunk(gasCount, 0, 100, 800f);
            Receive(full);
            system.FrameUpdate(1f);
            var emptied = new GasOverlayChunk(Vector2i.Zero);
            Receive(emptied);
            Assert.That(system.KsGetFade(emptied)?.Opacity(0, 0, 0), Is.EqualTo(100), "removed gas did not fade out");
            system.FrameUpdate(1f);
        });
    }

    /// <summary>
    ///     The update event the server sends must start a blend.
    /// </summary>
    [Test]
    public async Task NetworkedUpdateBlends()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitPost(() => SEntMan.EnsureComponent<GasTileOverlayComponent>(map.Grid.Owner));
        await Pair.RunTicksSync(5);

        GasOverlayUpdateEvent Event(byte opacity)
        {
            var gasCount = SEntMan.System<Content.Server.Atmos.EntitySystems.GasTileOverlaySystem>().VisibleGasId.Length;
            var ev = new GasOverlayUpdateEvent();
            ev.UpdatedChunks[SEntMan.GetNetEntity(map.Grid.Owner)] = new() { Chunk(gasCount, 0, opacity, 300f) };
            return ev;
        }

        // Long enough that the few ticks below cannot finish it.
        await OverrideCVar(Side.Server, Content.Shared.CCVar.CCVars.NetGasOverlayTickRate, 1f);
        await Server.WaitPost(() => SEntMan.EntityNetManager.SendSystemNetworkMessage(Event(100), Pair.Player.Channel));
        await Pair.RunTicksSync(3);
        await Server.WaitPost(() => SEntMan.EntityNetManager.SendSystemNetworkMessage(Event(200), Pair.Player.Channel));
        await Pair.RunTicksSync(3);

        await Client.WaitAssertion(() =>
        {
            var chunk = CEntMan.GetComponent<GasTileOverlayComponent>(Pair.ToClientUid(map.Grid.Owner)).Chunks[Vector2i.Zero];
            var fade = CEntMan.System<GasTileOverlaySystem>().KsGetFade(chunk);
            Assert.That(fade, Is.Not.Null, "the networked update did not start a blend");
            Assert.That(fade!.Opacity(0, 0, 200), Is.LessThan(200));
        });
    }

    public override PoolSettings PoolSettings => new() { Connected = true };
}
