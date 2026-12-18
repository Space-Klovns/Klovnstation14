using System.Numerics;
using Content.Shared._KS14.MysteryBox;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._KS14.MysteryBox;

/// <summary>
///     Draws the mystery box on the client: opens and closes the crate, raises and lowers the rolling prize prop
///         (swapping its texture each roll), outlines it while claimable, and shakes the crate when it is ready again.
/// </summary>
/// <remarks>
///     Sprite layers cannot be driven by the animation player (it only reaches layer texture, state and colour), so
///         this writes the prize layer each frame from the networked start time.
/// </remarks>
public sealed partial class KsMysteryBoxSystem : KsSharedMysteryBoxSystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;
    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;

    private static readonly ProtoId<ShaderPrototype> PrizeOutlineShaderId = "KsMysteryBoxPrizeOutline";

    [SubscribeLocalEvent]
    private void OnAfterAutoHandleState(Entity<KsMysteryBoxComponent> entity, ref AfterAutoHandleStateEvent args)
    {
        if (!_spriteQuery.TryGetComponent(entity.Owner, out var sprite))
            return;

        var spriteEntity = new Entity<SpriteComponent?>(entity.Owner, sprite);
        var open = IsOpen(entity.Comp.State);

        _spriteSystem.LayerSetRsiState(spriteEntity, KsMysteryBoxLayers.Base, open ? "woodenopen" : "wooden");
        _spriteSystem.LayerSetVisible(spriteEntity, KsMysteryBoxLayers.Prize, open);
        _spriteSystem.LayerSetVisible(spriteEntity, KsMysteryBoxLayers.Rays, open);

        if (IsClaimable(entity.Comp.State))
            sprite.LayerSetShader(KsMysteryBoxLayers.Prize, PrizeOutlineShaderId);
        else
            sprite.LayerSetShader(KsMysteryBoxLayers.Prize, (ShaderInstance?)null);

        // The prop starts hidden, so the next open begins by showing the initial icon again.
        entity.Comp.ShownRoll = -2;

        // The roll schedule changes only with the (networked) choose duration, so cache it here rather than
        // allocating a new list every frame.
        entity.Comp.RollTimes = GetRollTimes(entity.Comp.ChooseDuration);

        // Warm the prototype-icon cache here; a cold lookup inside the frame loop may spawn a dummy entity.
        foreach (var roll in entity.Comp.Rolls)
            _spriteSystem.GetPrototypeIcon(roll);
        _spriteSystem.GetPrototypeIcon(entity.Comp.InitialDisplay);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var curTime = _gameTiming.CurTime + _gameTiming.TickRemainder;
        var query = EntityQueryEnumerator<KsMysteryBoxComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var component, out var sprite))
        {
            var entity = new Entity<KsMysteryBoxComponent, SpriteComponent>(uid, component, sprite);

            if (IsOpen(entity.Comp1.State))
                UpdateProp(entity, curTime - entity.Comp1.ActivatedAt);

            UpdateShake(entity, curTime);
        }
    }

    private void UpdateProp(Entity<KsMysteryBoxComponent, SpriteComponent> entity, TimeSpan elapsed)
    {
        var component = entity.Comp1;
        var spriteEntity = new Entity<SpriteComponent?>(entity.Owner, entity.Comp2);

        var chooseSeconds = component.ChooseDuration.TotalSeconds;
        var presentSeconds = component.PresentDuration.TotalSeconds;
        var expireSeconds = component.ExpireDuration.TotalSeconds;
        var seconds = elapsed.TotalSeconds;

        float offset;
        float scale;
        if (seconds < chooseSeconds)
        {
            // Quad ease-out: f(x) = 1 - (1 - x)^2.
            var progress = (float)(seconds / chooseSeconds);
            var eased = 1f - (1f - progress) * (1f - progress);
            offset = float.Lerp(component.PrizeStartOffset, component.PrizeEndOffset, eased);
            scale = float.Lerp(component.PrizeStartScale, 1f, eased);
        }
        else if (seconds < chooseSeconds + presentSeconds)
        {
            offset = component.PrizeEndOffset;
            scale = 1f;
        }
        else
        {
            var progress = (float)Math.Clamp((seconds - chooseSeconds - presentSeconds) / expireSeconds, 0.0, 1.0);
            offset = float.Lerp(component.PrizeEndOffset, component.PrizeStartOffset, progress);
            scale = float.Lerp(1f, component.PrizeStartScale, progress);
        }

        var layerOffset = new Vector2(0f, offset);
        var layerScale = new Vector2(scale, scale);
        _spriteSystem.LayerSetOffset(spriteEntity, KsMysteryBoxLayers.Prize, layerOffset);
        _spriteSystem.LayerSetOffset(spriteEntity, KsMysteryBoxLayers.Rays, layerOffset);
        _spriteSystem.LayerSetScale(spriteEntity, KsMysteryBoxLayers.Prize, layerScale);
        _spriteSystem.LayerSetScale(spriteEntity, KsMysteryBoxLayers.Rays, layerScale);

        // No rolls to show; keep whatever texture the layer already holds.
        if (component.Rolls.Count == 0)
            return;

        // The shown roll is the last whose change time has passed; -1 shows the initial icon.
        var rollTimes = component.RollTimes;
        var shownRoll = -1;
        for (var i = rollTimes.Count - 1; i >= 0; i--)
        {
            if (rollTimes[i].TotalSeconds <= seconds)
            {
                shownRoll = i;
                break;
            }
        }

        // Defend against a stale schedule longer than the networked rolls (e.g. a mismatched choose duration).
        if (shownRoll >= component.Rolls.Count)
            shownRoll = component.Rolls.Count - 1;

        if (component.ShownRoll == shownRoll)
            return;

        var id = shownRoll >= 0 ? component.Rolls[shownRoll] : component.InitialDisplay;
        var icon = _spriteSystem.GetPrototypeIcon(id);
        _spriteSystem.LayerSetTexture(spriteEntity, KsMysteryBoxLayers.Prize, icon.Default);
        component.ShownRoll = shownRoll;
    }

    private void UpdateShake(Entity<KsMysteryBoxComponent, SpriteComponent> entity, TimeSpan curTime)
    {
        var component = entity.Comp1;
        var spriteEntity = new Entity<SpriteComponent?>(entity.Owner, entity.Comp2);

        var ready = component.ReadyAt;
        // ReadyAt is only set by a close, always to a time in the future, so a box that has never been
        // opened (ReadyAt == 0) does not shake at round start.
        var shaking = ready > TimeSpan.Zero
            && component.State is KsMysteryBoxState.CoolingDown or KsMysteryBoxState.Standby
            && curTime >= ready && curTime < ready + component.ShakeDuration;

        if (!shaking)
        {
            if (entity.Comp2.Offset != Vector2.Zero)
                _spriteSystem.SetOffset(spriteEntity, Vector2.Zero);

            return;
        }

        var shakeSteps = (int)Math.Ceiling(component.ShakeDuration / component.ShakeInterval);
        var position = (curTime - ready) / component.ShakeInterval;
        var step = (int)Math.Floor(position);
        var fraction = (float)(position - step);

        var range = (uint)(2 * component.ShakePixels + 1);
        var xPixels = float.Lerp(HashOffset(step, shakeSteps, range, entity),
            HashOffset(step + 1, shakeSteps, range, entity), fraction);

        _spriteSystem.SetOffset(spriteEntity, new Vector2(xPixels / EyeManager.PixelsPerMeter, 0f));
    }

    /// <summary>
    ///     The pixel offset of one shake step, deterministic per box and step, and back at zero once past the last step.
    /// </summary>
    private static int HashOffset(int step, int shakeSteps, uint range, Entity<KsMysteryBoxComponent> entity)
    {
        if (step >= shakeSteps)
            return 0;

        var value = (uint)step * 2654435761u ^ (uint)entity.Owner.Id;
        return (int)(value % range) - entity.Comp.ShakePixels;
    }
}
