using System.Numerics;
using Content.Client._KS14.Light;
using Content.Shared._KS14.Emissive;
using Robust.Client.ComponentTrees;
using Robust.Client.GameObjects;
using Robust.Shared.ComponentTrees;
using Robust.Shared.Physics;
using DrawDepth = Content.Shared.DrawDepth.DrawDepth;

namespace Content.Client._KS14.Emissive;

/// <summary>
///     Finds the sprites the engine draws over an emitter, so the bloom can be covered by them as the emitter itself is.
///         Gathers, filters and sorts into the engine's own sprite order; drawing is <see cref="EmissiveOverlay"/>'s.
/// </summary>
/// <remarks>
///     Only the sprites that can sort after an emitter and overlap its glow are gathered, from the grid's engine sprite
///         tree, for the emitters the caller passes (the ones in view). Costs one tree query per in-view emitter.
/// </remarks>
public sealed partial class KsEmissiveOcclusionSystem : EntitySystem
{
    /// <summary>
    ///     Anything below this alpha is too faint to cover a glow.
    /// </summary>
    public const float MinOccluderAlpha = 0.1f;

    private const float EdgeTouchMargin = 0.02f;

    private static readonly int GhostsDrawDepth = (int)DrawDepth.Ghosts;

    [Dependency] private KsAmbientOcclusionCasterSystem _ambientOcclusionCasterSystem = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;
    [Dependency] private EntityQuery<EmissiveLayersComponent> _emissiveQuery = default!;
    [Dependency] private EntityQuery<SpriteTreeComponent> _spriteTreeQuery = default!;

    // Scratch, reused so a frame allocates nothing.
    private readonly HashSet<EntityUid> _seen = new();
    private List<ComponentTreeEntry<SpriteComponent>> _candidates = new(); // not readonly: the tree query takes it by ref

    /// <summary>
    ///     Appends to <paramref name="result"/> every emitter in <paramref name="emitters"/> and every sprite that is drawn
    ///         over one and overlaps its glow, then sorts all of <paramref name="result"/> into draw order. The caller clears it.
    /// </summary>
    /// <param name="treeUid">The grid, or map, whose trees hold the emitters.</param>
    /// <param name="eyeRotation">The eye's rotation, which decides what is lower on screen.</param>
    public void GatherEmissionSprites(
        List<KsEmissionSprite> result,
        EntityUid treeUid,
        List<KsInViewEmitter> emitters,
        Angle eyeRotation)
    {
        _seen.Clear();
        var hasTree = _spriteTreeQuery.TryComp(treeUid, out var spriteTreeComponent);
        var treeWorldMatrix = _transformSystem.GetWorldMatrix(treeUid);

        // All of them first: one can also cover another, and only here is its glow known.
        foreach (var (emitter, glowBounds) in emitters)
        {
            if (_spriteQuery.TryComp(emitter.Uid, out var emitterSprite) && emitterSprite.Visible && _seen.Add(emitter.Uid))
                result.Add(MakeEmissionSprite(emitter.Uid, emitterSprite, emitter.Transform, eyeRotation, treeWorldMatrix.TransformBox(glowBounds)));
        }

        foreach (var (emitter, glowBounds) in emitters)
        {
            if (!hasTree || !_spriteQuery.TryComp(emitter.Uid, out var emitterSprite) || !emitterSprite.Visible)
                continue;

            // A sprite that only touches the edge covers nothing.
            var margin = MathF.Min(EdgeTouchMargin, MathF.Min(glowBounds.Width, glowBounds.Height) / 2f);
            var localBounds = glowBounds.Enlarged(-margin);
            var emitterDrawDepth = emitterSprite.DrawDepth;

            _candidates.Clear();
            spriteTreeComponent!.Tree.QueryAabb(ref _candidates,
                static (ref List<ComponentTreeEntry<SpriteComponent>> candidates, in ComponentTreeEntry<SpriteComponent> entry) =>
                {
                    candidates.Add(entry);
                    return true;
                },
                localBounds,
                approx: true);

            foreach (var candidate in _candidates)
            {
                // Cheapest first: what can't sort after the emitter or can't be seen, then the dedupe, then stealth.
                var candidateSprite = candidate.Component;
                if (candidateSprite.DrawDepth < emitterDrawDepth
                    || candidateSprite.DrawDepth >= GhostsDrawDepth
                    || !candidateSprite.Visible
                    || candidateSprite.DrawDepth == emitterDrawDepth && candidate.Transform.Anchored // anchored neighbours at the emitter's own depth only touch it
                    || candidateSprite.Color.A < MinOccluderAlpha
                    || _seen.Contains(candidate.Uid))
                    continue;

                // Stealth hides a sprite with a shader, so drawn black it would show its silhouette in the glow.
                if (_ambientOcclusionCasterSystem.IsStealthed(candidate.Uid))
                    continue;

                _seen.Add(candidate.Uid);
                result.Add(MakeEmissionSprite(candidate.Uid, candidateSprite, candidate.Transform, eyeRotation, glowBounds: default));
            }
        }

        result.Sort(KsEmissionSprite.DrawOrderComparer);
    }

    private KsEmissionSprite MakeEmissionSprite(EntityUid uid,
        SpriteComponent sprite,
        TransformComponent transform,
        Angle eyeRotation,
        Box2 glowBounds)
    {
        var (position, rotation) = _transformSystem.GetWorldPositionRotation(transform);
        var bounds = _spriteSystem.CalculateBounds((uid, sprite), position, rotation, eyeRotation);

        // The engine sorts by the bottom edge of the sprite's box on screen: the lowest point in the eye's frame, so a
        //      sprite lower on screen draws later. Its y runs down the screen, hence the sign.
        var lowest = MathF.Min(
            MathF.Min(eyeRotation.RotateVec(bounds.BottomLeft).Y, eyeRotation.RotateVec(bounds.BottomRight).Y),
            MathF.Min(eyeRotation.RotateVec(bounds.TopLeft).Y, eyeRotation.RotateVec(bounds.TopRight).Y));

        return new KsEmissionSprite(uid, sprite, _emissiveQuery.HasComp(uid), sprite.DrawDepth, sprite.RenderOrder, -lowest, position, rotation, bounds.CalcBoundingBox(), glowBounds);
    }
}

/// <summary>
///     An emitter whose bloom is drawn.
/// </summary>
/// <param name="GlowBounds">Holds its glowing layers, in the grid's frame.</param>
public readonly record struct KsInViewEmitter(ComponentTreeEntry<EmissiveLayersComponent> Entry, Box2 GlowBounds);

/// <summary>
///     A sprite to draw into the emission map, with the keys the engine orders sprites by.
/// </summary>
/// <param name="IsEmitter">Its emissive layers are drawn in colour; every other layer, and every layer of a sprite that isn't one, is black.</param>
/// <param name="SortY">Larger is lower on screen, which draws later.</param>
/// <param name="WorldPosition">Where it was when gathered, so drawing it needn't ask again.</param>
/// <param name="GlowBounds">Holds the glowing layers of an emitter that was passed in, in world space.</param>
public readonly record struct KsEmissionSprite(
    EntityUid Uid,
    SpriteComponent Sprite,
    bool IsEmitter,
    int DrawDepth,
    uint RenderOrder,
    float SortY,
    Vector2 WorldPosition,
    Angle WorldRotation,
    Box2 WorldBounds,
    Box2 GlowBounds)
{
    /// <summary>
    ///     The engine's own sprite order: draw depth, render order, how low on screen, then uid.
    /// </summary>
    public static readonly Comparison<KsEmissionSprite> DrawOrderComparer = static (a, b) =>
    {
        var comparison = a.DrawDepth.CompareTo(b.DrawDepth);
        if (comparison != 0)
            return comparison;

        comparison = a.RenderOrder.CompareTo(b.RenderOrder);
        if (comparison != 0)
            return comparison;

        comparison = a.SortY.CompareTo(b.SortY);
        return comparison != 0 ? comparison : a.Uid.CompareTo(b.Uid);
    };
}
