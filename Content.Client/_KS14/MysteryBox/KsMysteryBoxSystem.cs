using System.Numerics;
using Content.Client._KS14.Graphics;
using Content.Client.Viewport;
using Content.Shared._KS14.MysteryBox;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._KS14.MysteryBox;

/// <summary>
///     Draws the mystery box on the client: opens and closes the crate, raises and lowers the rolling prize prop
///         (showing each roll's whole sprite), outlines it while claimable, and shakes the crate when it is ready again.
/// </summary>
/// <remarks>
///     The prop is a client-side entity parented to the box, holding a copy of the rolled prototype's sprite with
///         every layer (a single layer on the box could only hold one texture, losing magazines, charge lights and
///         the like). It draws at the box's depth one render order up, so over the box and its rays. The outline is a
///         post-shader on the prop: as a layer shader it sampled the texture atlas past the edge of the prize's frame.
///     Sprites cannot be driven by the animation player (it only reaches layer texture, state and colour), so this
///         writes the prop's offset and scale each frame from the networked start time.
/// </remarks>
public sealed partial class KsMysteryBoxSystem : KsSharedMysteryBoxSystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;
    [Dependency] private AppearanceSystem _appearanceSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;

    private static readonly ProtoId<ShaderPrototype> PrizeOutlineShaderId = "KsMysteryBoxPrizeOutline";

    /// <summary>
    ///     The prize outline, one instance for every box; its width follows the main viewport's render scale, since a
    ///         post-shader works in screen pixels.
    /// </summary>
    private ShaderInstance? _outlineShader;

    private int _outlineRenderScale;

    /// <summary>
    ///     The layers of each prize's sprite, copied once from a spawned copy of it: a roll shows about twenty prizes, and
    ///         a gun spawns its magazine and every cartridge. Not per entity, so a cache in the system.
    /// </summary>
    private readonly Dictionary<EntProtoId, EntityUid> _spriteTemplates = new();

    /// <summary>
    ///     The server rolls; a predicted activation starts with no rolls, and the prop shows the initial icon until the
    ///         server's state brings them.
    /// </summary>
    protected override bool RollPrizes(Entity<KsMysteryBoxComponent> entity)
    {
        // A box with nothing to roll stays shut on the server, so the client must not open it (and start its jingle).
        //      A pool built by component is the server's to resolve; if it comes up empty, the closed state cuts the sounds.
        if (entity.Comp.Prizes.Count == 0 && entity.Comp.PrizeComponents.Count == 0)
            return false;

        // A new list, not a cleared one: the last applied state may hold this one, and the reset to it must find it intact.
        entity.Comp.Rolls = new List<EntProtoId>();
        return true;
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _outlineShader?.Dispose();
        _outlineShader = null;
        ClearSpriteTemplates();
    }

    [SubscribeLocalEvent]
    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (args.WasModified<EntityPrototype>())
            ClearSpriteTemplates();
    }

    private void ClearSpriteTemplates()
    {
        foreach (var template in _spriteTemplates.Values)
        {
            QueueDel(template);
        }

        _spriteTemplates.Clear();
    }

    /// <summary>
    ///     Cuts the opener's predicted jingle and open sound once the box no longer shows their activation: someone else
    ///         claimed it or opened it first, or the server refused the open. The server leaves the opener out of its own
    ///         copies, so these are all they hear, and nothing else would stop them.
    /// </summary>
    private void StopStaleOpenerSounds(KsMysteryBoxComponent component)
    {
        if (component.JingleAudio == null && component.OpenAudio == null)
            return;

        if (IsOpen(component.State) && component.ActivatedAt == component.OpenerSoundsActivatedAt)
            return;

        component.JingleAudio = _audioSystem.Stop(component.JingleAudio);
        component.OpenAudio = _audioSystem.Stop(component.OpenAudio);
    }

    [SubscribeLocalEvent]
    private void OnAfterAutoHandleState(Entity<KsMysteryBoxComponent> entity, ref AfterAutoHandleStateEvent args)
    {
        // The roll schedule changes only with the (networked) choose duration, so cache it here rather than
        // allocating a new list every frame.
        entity.Comp.RollTimes = GetRollTimes(entity.Comp.ChooseDuration);
    }

    [SubscribeLocalEvent]
    private void OnShutdown(Entity<KsMysteryBoxComponent> entity, ref ComponentShutdown args)
    {
        DeletePrizeProp(entity);
    }

    private void EnsurePrizeProp(Entity<KsMysteryBoxComponent> entity)
    {
        if (entity.Comp.PrizeProp is { } existing && !TerminatingOrDeleted(existing))
            return;

        var prop = Spawn(null, new EntityCoordinates(entity.Owner, Vector2.Zero));
        EnsureComp<SpriteComponent>(prop);
        entity.Comp.PrizeProp = prop;
        entity.Comp.ShownRoll = -2;
    }

    private void DeletePrizeProp(Entity<KsMysteryBoxComponent> entity)
    {
        if (entity.Comp.PrizeProp is not { } prop)
            return;

        entity.Comp.PrizeProp = null;
        QueueDel(prop);
    }

    private ShaderInstance GetOutlineShader()
    {
        _outlineShader ??= ProtoMan.Index(PrizeOutlineShaderId).InstanceUnique();

        var renderScale = Math.Max(1, _eyeManager.MainViewport.GetRenderScale());
        if (renderScale != _outlineRenderScale)
        {
            _outlineShader.SetParameter("outline_width", (float)renderScale);
            _outlineRenderScale = renderScale;
        }

        return _outlineShader;
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var curTime = _gameTiming.CurTime + _gameTiming.TickRemainder;

        // Keeps the shared outline's width in step with the render scale, which a window resize changes.
        if (_outlineShader != null)
            GetOutlineShader();

        var query = EntityQueryEnumerator<KsMysteryBoxComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var component, out var sprite))
        {
            var entity = new Entity<KsMysteryBoxComponent, SpriteComponent>(uid, component, sprite);

            StopStaleOpenerSounds(component);
            UpdateOpen(entity);

            if (component.ShownOpen == true && component.PrizeProp is { } prop && _spriteQuery.TryGetComponent(prop, out var propSprite))
                UpdateProp(entity, (prop, propSprite), curTime - entity.Comp1.ActivatedAt);

            UpdateShake(entity, curTime);
        }
    }

    /// <summary>
    ///     Opens or closes the crate's sprite and makes or drops the prize prop to match the box's state. Read each frame
    ///         rather than on a state, so a predicted open or claim shows at once, and the state resets and re-predictions
    ///         between two frames never make and drop a prop.
    /// </summary>
    private void UpdateOpen(Entity<KsMysteryBoxComponent, SpriteComponent> entity)
    {
        var component = entity.Comp1;
        var open = IsOpen(component.State);

        if (component.ShownOpen != open)
        {
            var spriteEntity = new Entity<SpriteComponent?>(entity.Owner, entity.Comp2);
            _spriteSystem.LayerSetRsiState(spriteEntity, KsMysteryBoxLayers.Base, open ? "woodenopen" : "wooden");
            _spriteSystem.LayerSetVisible(spriteEntity, KsMysteryBoxLayers.Rays, open);
            component.ShownOpen = open;
        }

        if (!open)
        {
            DeletePrizeProp((entity.Owner, component));
            return;
        }

        EnsurePrizeProp((entity.Owner, component));

        // Claimability changes the outline, which the next roll copy sets.
        var claimable = IsClaimable(component.State);
        if (component.ShownClaimable != claimable)
        {
            component.ShownClaimable = claimable;
            component.ShownRoll = -2;
        }
    }

    private void UpdateProp(Entity<KsMysteryBoxComponent, SpriteComponent> entity, Entity<SpriteComponent> prop, TimeSpan elapsed)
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

        // The roll's sprite goes in first: copying a sprite also copies its offset and scale.
        UpdatePropRoll(entity, prop, elapsed.TotalSeconds);

        var layerOffset = new Vector2(0f, offset);
        var layerScale = new Vector2(scale, scale);
        _spriteSystem.SetOffset(prop.AsNullable(), layerOffset);
        _spriteSystem.SetScale(prop.AsNullable(), layerScale);
        _spriteSystem.LayerSetOffset(spriteEntity, KsMysteryBoxLayers.Rays, layerOffset);
        _spriteSystem.LayerSetScale(spriteEntity, KsMysteryBoxLayers.Rays, layerScale);
    }

    private void UpdatePropRoll(Entity<KsMysteryBoxComponent, SpriteComponent> entity, Entity<SpriteComponent> prop, double seconds)
    {
        var component = entity.Comp1;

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

        // Defend against a schedule longer than the networked rolls (a mismatched choose duration, or a predicted
        // activation whose rolls have not arrived yet, which shows the initial icon).
        if (shownRoll >= component.Rolls.Count)
            shownRoll = component.Rolls.Count - 1;

        if (component.ShownRoll == shownRoll)
            return;

        var id = shownRoll >= 0 ? component.Rolls[shownRoll] : component.InitialDisplay;
        CopyPrototypeSprite(id, prop);

        // Over the box, rays included, whatever depth and rotation the prize's own sprite asks for.
        _spriteSystem.SetDrawDepth(prop.AsNullable(), entity.Comp2.DrawDepth);
        prop.Comp.RenderOrder = entity.Comp2.RenderOrder + 1;
        _spriteSystem.SetRotation(prop.AsNullable(), Angle.Zero);
        prop.Comp.NoRotation = true;
        _spriteSystem.SetVisible(prop.AsNullable(), true);

        // After the copy, which replaces the prop's post-shaders with the prize's own (none).
        if (component.ShownClaimable)
        {
            _spriteSystem.SetPostShader(prop.AsNullable(), new SpriteComponent.PostShaderArgs(KsPostShaderIds.MysteryBoxPrizeOutline, GetOutlineShader())
            {
                After = KsPostShaderIds.AfterBaseEffects,
            });
        }

        component.ShownRoll = shownRoll;
    }

    /// <summary>
    ///     Gives <paramref name="prop"/> every layer of <paramref name="id"/>'s sprite, as it looks once its
    ///         visualizers have run (a gun with its magazine and charge shown full).
    /// </summary>
    private void CopyPrototypeSprite(EntProtoId id, Entity<SpriteComponent> prop)
    {
        if (!ProtoMan.HasIndex(id))
            return;

        if (!_spriteTemplates.TryGetValue(id, out var template) || TerminatingOrDeleted(template))
        {
            // Spawned once, its sprite copied, and the spawn (with whatever it filled its containers with) dropped.
            template = Spawn(null, MapCoordinates.Nullspace);
            var templateSprite = EnsureComp<SpriteComponent>(template);
            var dummy = Spawn(id, MapCoordinates.Nullspace);
            if (_spriteQuery.TryGetComponent(dummy, out var dummySprite))
            {
                _appearanceSystem.OnChangeData(dummy, dummySprite);
                _spriteSystem.CopySprite((dummy, dummySprite), (template, templateSprite));
            }

            Del(dummy);
            _spriteTemplates[id] = template;
        }

        if (_spriteQuery.TryGetComponent(template, out var cachedSprite))
            _spriteSystem.CopySprite((template, cachedSprite), prop.AsNullable());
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
