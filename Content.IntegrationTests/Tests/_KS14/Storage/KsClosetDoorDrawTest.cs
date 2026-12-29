#nullable enable
#pragma warning disable RA0002 // the test holds a swing still by hand
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Client._KS14.Storage.ClosetDoor;
using Content.IntegrationTests.Tests._KS14.Graphics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._KS14.CCVar;
using Content.Shared.Storage.EntitySystems;
using NUnit.Framework;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.Storage;

/// <summary>
///     What the closet door overlays draw, in what order and through which stencil shader. A set of shaders in the wrong
///         order shows a door through the closet in front of it, or a closet's contents outside its doorway.
/// </summary>
[TestOf(typeof(KsClosetDoorOverlay))]
public sealed class KsClosetDoorDrawTest : InteractionTest
{
    private static readonly EntProtoId LockerPrototype = "LockerSteel";
    private static readonly EntProtoId ItemPrototype = "Crowbar";

    // Not static: the YAML linter checks static ids on the server too, which has no shader prototypes.
    private readonly ProtoId<ShaderPrototype> _doorwayReset = "KsStencilResetSecondBit";
    private readonly ProtoId<ShaderPrototype> _doorwayMask = "KsStencilMaskSecondBit";
    private readonly ProtoId<ShaderPrototype> _doorwayClear = "KsStencilClearSecondBit";
    private readonly ProtoId<ShaderPrototype> _doorwayDraw = "KsStencilSecondBitDraw";
    private readonly ProtoId<ShaderPrototype> _occluderReset = "KsStencilResetThirdBit";
    private readonly ProtoId<ShaderPrototype> _occluderMask = "KsStencilMaskThirdBit";
    private readonly ProtoId<ShaderPrototype> _occluderClear = "KsStencilClearThirdBit";

    private readonly ProtoId<ShaderPrototype> _occludedDraw = "KsStencilOutsideThirdBitDraw";

    // The door drawn without a stencil shader: in whole sprite pixels, through an instance per draw, or with no shader.
    private const string Door = "snapped door";
    private const string PlainDoor = "plain door";

    /// <summary>
    ///     The stages of a drawing, in order: the stencil shader's id, <see cref="PlainDoor"/> for no shader, or
    ///         <see cref="Door"/> for any other, with repeats left out.
    /// </summary>
    private List<string> GetStages(KsRecordingWorldHandle handle)
    {
        ProtoId<ShaderPrototype>[] stencilShaders =
            [_doorwayReset, _doorwayMask, _doorwayClear, _doorwayDraw, _occluderReset, _occluderMask, _occluderClear, _occludedDraw];
        var names = stencilShaders.ToDictionary(id => Client.ProtoMan.Index(id).Instance(), id => id.Id);

        var stages = new List<string>();
        foreach (var draw in handle.Draws)
        {
            var stage = draw.Shader == null ? PlainDoor : names.GetValueOrDefault(draw.Shader, Door);
            if (stages.LastOrDefault() != stage)
                stages.Add(stage);
        }

        return stages;
    }

    private async Task<KsRecordingWorldHandle> Record<T>() where T : KsClosetDoorOverlay
    {
        KsRecordingWorldHandle handle = default!;
        await Client.WaitPost(() =>
        {
            var coordinates = CEntMan.System<SharedTransformSystem>().ToMapCoordinates(CEntMan.GetCoordinates(TargetCoords));
            handle = KsOverlayRecorder.Record(Client.ResolveDependency<IClyde>(),
                Client.ResolveDependency<IOverlayManager>().GetOverlay<T>(),
                new Eye { Position = coordinates },
                CEntMan.System<SharedMapSystem>().GetMap(coordinates.MapId),
                new Vector2(12f, 12f));
        });

        Assert.That(handle.GetShader(), Is.Null, "a shader was left in use");
        Assert.That(handle.GetTransform(), Is.EqualTo(Matrix3x2.Identity), "a transform was left set");
        return handle;
    }

    /// <param name="offset">Metres from the interaction target's place.</param>
    private async Task<NetEntity> SpawnCloset(Vector2 offset, bool open, EntProtoId? contents = null)
    {
        // On the grid, like the others: a closet off it is drawn apart from them, with the map's.
        await SetTile(Plating, SEntMan.GetNetCoordinates(SEntMan.GetCoordinates(TargetCoords).Offset(offset)), MapData.Grid);

        NetEntity closet = default;
        await Server.WaitPost(() =>
        {
            var coordinates = SEntMan.GetCoordinates(TargetCoords).Offset(offset);
            var closetUid = SEntMan.SpawnEntity(LockerPrototype, coordinates);
            closet = SEntMan.GetNetEntity(closetUid);

            var storageSystem = SEntMan.System<SharedEntityStorageSystem>();
            if (contents != null)
                storageSystem.Insert(SEntMan.SpawnEntity(contents, coordinates), closetUid);

            if (open)
                storageSystem.OpenStorage(closetUid);
        });
        await RunTicks(5);
        return closet;
    }

    /// <summary>
    ///     Starts a closet closing and holds it <paramref name="progress"/> of the way through the swing.
    /// </summary>
    private async Task HoldClosing(NetEntity closet, float progress)
    {
        await Server.WaitPost(() => SEntMan.System<SharedEntityStorageSystem>().CloseStorage(SEntMan.GetEntity(closet)));
        await RunTicks(3);
        await Client.WaitPost(() =>
        {
            var doorComponent = CEntMan.GetComponent<KsClosetDoorVisualsComponent>(CEntMan.GetEntity(closet));

            // Real time drives a swing, so one this long doesn't move in a test's time.
            doorComponent.Duration = TimeSpan.FromHours(10);
            doorComponent.AnimationStart = Client.ResolveDependency<IGameTiming>().RealTime - doorComponent.Duration * progress;
        });
        await RunTicks(2);
        await Client.WaitAssertion(() => Assert.That(CEntMan.System<KsClosetDoorSystem>().IsAnimating(CEntMan.GetEntity(closet)), "the swing already ended"));
    }

    [Test]
    public async Task AnOpenDoorIsDrawnOutsideTheClosetInFrontOfIt()
    {
        await SpawnCloset(Vector2.Zero, open: true);
        var alone = await Record<KsClosetDoorBackOverlay>();
        Assert.That(GetStages(alone), Is.EqualTo(new[] { Door }), "nothing is in front of it");

        await SpawnCloset(new Vector2(0f, 1f), open: false);
        var behind = await Record<KsClosetDoorBackOverlay>();
        Assert.That(GetStages(behind), Is.EqualTo(new[] { Door }), "a closet higher on screen is behind it");
        Assert.That(behind.Draws[0].Shader, Is.SameAs(alone.Draws[0].Shader), "each frame reuses the instances of the last, or the next check of them says nothing");

        await SpawnCloset(new Vector2(0f, -1f), open: false);
        var covered = await Record<KsClosetDoorBackOverlay>();
        Assert.That(GetStages(covered), Is.EqualTo(new[] { _occluderReset.Id, _occluderMask.Id, Door, _occluderClear.Id }));

        // Both snapping shaders are instances made as needed, so they are only known by which draw they were seen in.
        Assert.That(covered.Draws.Select(draw => draw.Shader), Does.Not.Contain(alone.Draws[0].Shader), "the snapped door isn't masked");

        var mask = Client.ProtoMan.Index(_occluderMask).Instance();
        var clear = Client.ProtoMan.Index(_occluderClear).Instance();
        Assert.That(covered.Draws.Where(draw => draw.Shader == clear).Select(draw => draw with { Shader = null }),
            Is.EqualTo(covered.Draws.Where(draw => draw.Shader == mask).Select(draw => draw with { Shader = null })),
            "what is cleared is not what was masked");

        Assert.That((await Record<KsClosetDoorFrontOverlay>()).Draws, Is.Empty, "an open door shows its back only");
    }

    [Test]
    public async Task AnUnsnappedDoorIsDrawnOutsideTheClosetInFrontOfIt()
    {
        await SpawnCloset(Vector2.Zero, open: true);
        await SetPixelSnap(false);
        try
        {
            Assert.That(GetStages(await Record<KsClosetDoorBackOverlay>()), Is.EqualTo(new[] { PlainDoor }), "nothing is in front of it");

            await SpawnCloset(new Vector2(0f, -1f), open: false);
            Assert.That(GetStages(await Record<KsClosetDoorBackOverlay>()),
                Is.EqualTo(new[] { _occluderReset.Id, _occluderMask.Id, _occludedDraw.Id, _occluderClear.Id }));
        }
        finally
        {
            await SetPixelSnap(KsCCVars.ClosetDoorPixelSnap.DefaultValue);
        }
    }

    private async Task SetPixelSnap(bool pixelSnap)
    {
        await Client.WaitPost(() => Client.ResolveDependency<IConfigurationManager>().SetCVar(KsCCVars.ClosetDoorPixelSnap, pixelSnap));
    }

    [Test]
    public async Task OpenDoorsAreDrawnBackToFront()
    {
        // The middle one first: a tile that touches no other would split off into a grid of its own.
        await SpawnCloset(Vector2.Zero, open: true);
        await SpawnCloset(new Vector2(0f, -1f), open: true);
        await SpawnCloset(new Vector2(0f, 1f), open: true);

        var handle = await Record<KsClosetDoorBackOverlay>();
        var masks = new[] { _occluderReset, _occluderMask, _occluderClear }.Select(id => Client.ProtoMan.Index(id).Instance()).ToArray();
        var heights = handle.Draws.Where(draw => !masks.Contains(draw.Shader)).Select(draw => draw.Transform.Translation.Y).ToArray();
        Assert.That(heights, Has.Length.EqualTo(3));
        Assert.That(heights, Is.Ordered.Descending, "the lowest on screen is drawn last");
    }

    [Test]
    public async Task AClosingClosetDrawsItsContentsInItsDoorway()
    {
        var closet = await SpawnCloset(Vector2.Zero, open: false, ItemPrototype);
        await Server.WaitPost(() => SEntMan.System<SharedEntityStorageSystem>().OpenStorage(SEntMan.GetEntity(closet)));
        await RunTicks(5);
        string[] contentStages = [_doorwayReset.Id, _doorwayMask.Id, _doorwayDraw.Id, _doorwayClear.Id];

        // Barely begun: the door still shows its back, over the contents.
        await HoldClosing(closet, progress: 0.05f);
        Assert.That(GetStages(await Record<KsClosetDoorBackOverlay>()), Is.EqualTo(contentStages.Append(Door)));
        Assert.That((await Record<KsClosetDoorFrontOverlay>()).Draws, Is.Empty);

        // Nearly shut: its front is drawn over mobs instead, the contents still in the doorway.
        await HoldClosing(closet, progress: 0.9f);
        Assert.That(GetStages(await Record<KsClosetDoorBackOverlay>()), Is.EqualTo(contentStages));
        Assert.That(GetStages(await Record<KsClosetDoorFrontOverlay>()), Is.EqualTo(new[] { Door }));
    }
}
