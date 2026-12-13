using Content.Client._KS14.Graphics;
using Content.Shared._KS14.BluespaceTear;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._KS14.BluespaceTear;

/// <summary>
///     Draws a bluespace tear: a post-shader over the tear entity's own sprite that reads the screen behind it, so the
///         crack can split the scene and shove it aside, then knit shut. Driven each frame from the tear's start time;
///         taken off once it has sealed, leaving whatever else the sprite shows.
/// </summary>
public sealed partial class KsBluespaceTearVisualsSystem : EntitySystem
{
    private static readonly ProtoId<ShaderPrototype> TearShader = "KsBluespaceTear";

    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;
    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;
    [Dependency] private EntityQuery<KsBluespaceTearVisualsComponent> _visualsQuery = default!;

    [SubscribeLocalEvent]
    private void OnTearStartup(Entity<KsBluespaceTearComponent> entity, ref ComponentStartup args)
    {
        if (_visualsQuery.HasComp(entity) || !_spriteQuery.TryComp(entity, out var spriteComponent))
            return;

        if (_spriteSystem.LayerMapTryGet((entity.Owner, spriteComponent), KsBluespaceTearLayers.Canvas, out var canvasIndex, logMissing: false))
            _spriteSystem.LayerSetScale((entity.Owner, spriteComponent), canvasIndex, entity.Comp.Size);

        var visualsComponent = AddComp<KsBluespaceTearVisualsComponent>(entity);
        visualsComponent.Shader = ProtoMan.Index(TearShader).InstanceUnique();
        visualsComponent.SeenTime = _gameTiming.CurTime;
        visualsComponent.Seed = entity.Owner.Id % 97 * 0.731f;
        ApplyParameters((entity.Owner, entity.Comp, visualsComponent));

        // Reads the screen behind it, to warp: that is a screen copy each frame, for the second or so it is open.
        _spriteSystem.SetPostShader((entity.Owner, spriteComponent), new SpriteComponent.PostShaderArgs(KsPostShaderIds.BluespaceTear, visualsComponent.Shader)
        {
            Before = KsPostShaderIds.BeforeOutlines,
            GetScreenTexture = true,
        });
    }

    [SubscribeLocalEvent]
    private void OnTearShutdown(Entity<KsBluespaceTearComponent> entity, ref ComponentShutdown args)
    {
        if (_visualsQuery.TryComp(entity, out var visualsComponent))
            Seal((entity.Owner, visualsComponent));
    }

    [SubscribeLocalEvent]
    private void OnVisualsShutdown(Entity<KsBluespaceTearVisualsComponent> entity, ref ComponentShutdown args)
    {
        // Whichever way it goes, the instance is ours to dispose.
        entity.Comp.Shader?.Dispose();
        entity.Comp.Shader = null;
    }

    /// <summary>
    ///     Takes the tear off the sprite, and its client half off the entity.
    /// </summary>
    private void Seal(Entity<KsBluespaceTearVisualsComponent> entity)
    {
        if (!TerminatingOrDeleted(entity) && _spriteQuery.TryComp(entity, out var spriteComponent))
            _spriteSystem.RemovePostShader((entity.Owner, spriteComponent), KsPostShaderIds.BluespaceTear);

        RemCompDeferred<KsBluespaceTearVisualsComponent>(entity);
    }

    /// <summary>
    ///     Every uniform, every frame: they belong to the program, so one left alone would draw another tear's.
    /// </summary>
    private static void ApplyParameters(Entity<KsBluespaceTearComponent, KsBluespaceTearVisualsComponent> entity)
    {
        var (_, tearComponent, visualsComponent) = entity;
        if (visualsComponent.Shader is not { } shader)
            return;

        shader.SetParameter("progress", visualsComponent.Progress);
        shader.SetParameter("seed", visualsComponent.Seed);
        shader.SetParameter("strength", tearComponent.Strength);
        shader.SetParameter("tearWidth", tearComponent.Width);
        shader.SetParameter("aspect", tearComponent.Size.Y > 0f ? tearComponent.Size.X / tearComponent.Size.Y : 1f);
        shader.SetParameter("tearColor", tearComponent.Color);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var curTime = _gameTiming.CurTime + _gameTiming.TickRemainder;

        var enumerator = EntityQueryEnumerator<KsBluespaceTearVisualsComponent, KsBluespaceTearComponent>();
        while (enumerator.MoveNext(out var uid, out var visualsComponent, out var tearComponent))
        {
            // One sealed this frame is shut down but still stored.
            if (visualsComponent.LifeStage > ComponentLifeStage.Running)
                continue;

            var startTime = tearComponent.StartTime ?? visualsComponent.SeenTime;
            visualsComponent.Progress = tearComponent.Duration > TimeSpan.Zero
                ? (float)Math.Clamp((curTime - startTime) / tearComponent.Duration, 0d, 1d)
                : 1f;

            if (visualsComponent.Progress >= 1f)
            {
                Seal((uid, visualsComponent));
                continue;
            }

            ApplyParameters((uid, tearComponent, visualsComponent));
        }
    }
}
