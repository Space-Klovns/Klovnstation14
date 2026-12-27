using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Shared._KS14.Deferral;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Reaction;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared._KS14.OverlayStains;

/// <summary>
///     Used for applying stains, visualised via overlays, onto things.
/// </summary>
public sealed partial class StainSystem : EntitySystem
{
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<StainedComponent> _stainedQuery;
    [Dependency] private EntityQuery<StainableComponent> _stainableQuery;

    /// <summary>
    ///     Texture used for a stain when no other texture is specified.
    /// </summary>
    public static readonly SpriteSpecifier DefaultStainTexture =
        new SpriteSpecifier.Rsi(new ResPath("/Textures/Effects/crayondecals.rsi"), "splatter");

    /// <summary>
    ///     Reactive group a stained entity joins, so that reagents in it wash the stains off by touch.
    ///         Which reagents clean is up to the reagents: see their reactiveEffects.
    /// </summary>
    public static readonly ProtoId<ReactiveGroupPrototype> CleaningGroup = "KsStainCleaning";

    /// <summary>
    ///     Maximum number of stains on one entity. When trying to create
    ///         a stain on an entity that is at the maximum number of stains,
    ///         the oldest stain will be truncated first.
    /// </summary>
    public const int MaxStains = 25;

    /// <summary>
    ///     Removes <see cref="StainedComponent"/> from the specified uid.
    /// </summary>
    public void CleanEntity(Entity<StainedComponent?> entity)
    {
        if (!_stainedQuery.Resolve(entity, ref entity.Comp))
            return;

        if (TryComp<ReactiveComponent>(entity, out var reactiveComponent))
        {
            // Deferred: this runs from inside the reaction that is enumerating the groups
            if (entity.Comp.AddedCleaningGroup)
                SynchronousDeferralSystem.Defer(() => reactiveComponent.ReactiveGroups?.Remove(CleaningGroup));

            // clean up
            if (entity.Comp.OwnsBoundReactiveComponent)
            {
                entity.Comp.OwnsBoundReactiveComponent = false;
                RemCompDeferred(entity.Owner, reactiveComponent);
            }
        }

        RemComp(entity, entity.Comp);
    }

    /// <summary>
    ///     Ensures that <see cref="StainedComponent"/> exists on the entity,
    ///         adding it if it is not already present.
    /// </summary>
    /// <param name="component">Will not be null.</param>
    public void EnsureStainedComponent(EntityUid uid, [NotNull] ref StainedComponent? component)
    {
        if (_stainedQuery.Resolve(uid, ref component, logMissing: false))
            return;

        component = AddComp<StainedComponent>(uid);
        Dirty(uid, component);
    }

    /// <summary>
    ///     Adds a stain to an entity with an existing <see cref="StainedComponent"/> and
    ///         does necessary logic to handle doing so.
    /// </summary>
    /// <param name="direction">
    ///     Side of the entity the stain is on, rounded to a cardinal. Defaults to the side <paramref name="offset"/> points at.
    /// </param>
    public void AddOffsetStain(in Entity<StainedComponent> entity, in Vector2 offset, in Color color, float rotationScale = 0f, SpriteSpecifier? texture = null, Angle? direction = null)
    {
        if (!_stainableQuery.HasComponent(entity))
            return;

        if (entity.Comp.Stains.Count >= MaxStains)
            entity.Comp.Stains.RemoveAt(0); // remove oldest

        entity.Comp.Stains.Add(BuildStain(offset, color, rotationScale, texture, direction));

        // only set to true if we made a reactivecomponent on the entity, otherwise don't
        entity.Comp.OwnsBoundReactiveComponent |= !EnsureComp<ReactiveComponent>(entity, out var reactiveComponent);

        reactiveComponent.ReactiveGroups ??= new();
        // An entity already in the group (from its prototype) keeps it as it is, and keeps it once clean
        if (!reactiveComponent.ReactiveGroups.ContainsKey(CleaningGroup))
        {
            reactiveComponent.ReactiveGroups[CleaningGroup] = new() { ReactionMethod.Touch };
            entity.Comp.AddedCleaningGroup = true;
        }

        Dirty(entity);
    }

    /// <summary>
    ///     Applies a stain to an entity, with a specified position offset from the center of
    ///         the entity.
    /// </summary>
    public void ApplyOffsetStain(Entity<StainedComponent?> entity, in Vector2 offset, in Color color, float rotationScale = 0f, SpriteSpecifier? texture = null, Angle? direction = null)
    {
        if (!_stainableQuery.HasComponent(entity))
            return;

        EnsureStainedComponent(entity.Owner, ref entity.Comp);
        AddOffsetStain(entity!, offset, color, rotationScale, texture, direction);
    }

    /// <summary>
    ///     Applies a stain to an entity, coming from some <see cref="EntityCoordinates"/>.
    /// </summary>
    /// <param name="offset">Offset to apply to source position.</param>
    public void ApplyStain(Entity<TransformComponent?, StainedComponent?> entity, in EntityCoordinates sourceCoordinates, in Color color, float rotationScale = 0f, float coefficient = 1f, SpriteSpecifier? texture = null, Angle? direction = null)
    {
        if (!_stainableQuery.HasComponent(entity))
            return;

        EntityManager.TransformQuery.Resolve(entity, ref entity.Comp1);
        EnsureStainedComponent(entity.Owner, ref entity.Comp2);

        var offset = GetStainOffset(entity.Comp1!, sourceCoordinates, coefficient);
        AddOffsetStain((entity, entity.Comp2), offset, color, rotationScale, texture, direction);
    }

    /// <summary>
    ///     Shows on this client the stain <see cref="ApplyStain"/> would apply, without applying it: for a prediction that
    ///         is never run again (the hit of a client's kept copy of its own shot), whose write to the networked
    ///         <see cref="StainedComponent"/> the next state would undo. Does nothing on the server.
    /// </summary>
    /// <param name="rotationScale">Rolled for this hit and entity, as the server's is told by it.</param>
    public void PredictKeptStain(EntityUid uid, in EntityCoordinates sourceCoordinates, in Color color, float rotationScale, float coefficient, SpriteSpecifier texture)
    {
        if (!_stainableQuery.HasComponent(uid))
            return;

        var offset = GetStainOffset(Transform(uid), sourceCoordinates, coefficient);
        var ev = new KsKeptStainPredictedEvent(BuildStain(offset, color, rotationScale, texture, direction: null));
        RaiseLocalEvent(uid, ref ev);
    }

    private static StainData BuildStain(in Vector2 offset, in Color color, float rotationScale, SpriteSpecifier? texture, Angle? direction)
    {
        return new StainData
        {
            Texture = texture ?? DefaultStainTexture,
            Offset = offset,
            Rotation = rotationScale,
            Direction = (direction ?? GetOffsetDirection(offset)).RoundToCardinalAngle(),
            Color = color,
        };
    }

    /// <summary>
    ///     Where on an entity a stain coming from <paramref name="sourceCoordinates"/> goes: on the side facing them,
    ///         <paramref name="coefficient"/> from the centre.
    /// </summary>
    private Vector2 GetStainOffset(TransformComponent transformComponent, in EntityCoordinates sourceCoordinates, float coefficient)
    {
        Vector2 sourceRelativeToEntityPosition;

        // just do relative if we can save a bit of calculation with it
        if (transformComponent.ParentUid == sourceCoordinates.EntityId)
            sourceRelativeToEntityPosition = transformComponent.LocalPosition - sourceCoordinates.Position;
        else
        {
            var sourceWorldPosition = Vector2.Transform(sourceCoordinates.Position, _transformSystem.GetWorldMatrix(sourceCoordinates.EntityId));
            sourceRelativeToEntityPosition = transformComponent.LocalPosition - Vector2.Transform(sourceWorldPosition, _transformSystem.GetInvWorldMatrix(transformComponent.ParentUid));
        }

        // A source right at the entity's centre has no side to stain, and normalizing it would give NaN.
        return sourceRelativeToEntityPosition.IsLengthZero() ? Vector2.Zero : sourceRelativeToEntityPosition.Normalized() * -coefficient;
    }

    /// <summary>
    ///     Direction a stain with the given offset faces; the stain sits on the side of the entity its offset points at.
    /// </summary>
    private static Angle GetOffsetDirection(in Vector2 offset)
        => offset.IsLengthZero() ? Angle.Zero : offset.ToWorldAngle();
}
