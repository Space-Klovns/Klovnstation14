using Content.Client._KS14.Standing;
using Content.Client.DamageState;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;

namespace Content.Client._KS14.SpriteDepth;

/// <summary>
///     Where an entity's sprite is drawn when several things want to move it from its own draw depth: standing on a climbable
///         raises it, being buckled facing away lowers it. Each of those is a contributor, answering
///         <see cref="KsGetDrawDepthEvent"/>, and calls <see cref="Refresh"/> when its answer may have changed; the depth
///         the sprite ends up at is worked out from all of them together, over a base depth kept here.
/// </summary>
/// <remarks>
///     <para>
///         Upstream's way is for each system to save the depth, set its own, and put the saved one back. Two of them
///         at once put each other's depth back, for good: a mob buckled to a chair that is killed, then unbuckled and
///         revived, is left at the chair's depth for the rest of the round.
///     </para>
///     <para>
///         The base depth is the depth the sprite would have with none of the contributors. It follows what other
///         systems do to the sprite meanwhile: <see cref="DamageStateVisualizerSystem"/> drops a corpse to
///         <c>DeadMobs</c> and <see cref="KsDownedDrawDepthSystem"/> a lying mob to its own depth, each saving the depth
///         it found and putting it back later. So neither saves a contributor's depth, the contribution is taken off before
///         they look (<see cref="KsDrawDepthBaseSystem"/>), and a contributor lays it again after, from its
///         <c>AppearanceChangeEvent</c> handler ordered after both, by calling <see cref="Refresh"/>: whatever depth the
///         sprite has then is the new base.
///     </para>
/// </remarks>
public sealed partial class KsDrawDepthSystem : EntitySystem
{
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<KsDrawDepthComponent> _drawDepthQuery = default!;
    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;

    /// <summary>
    ///     Which way <paramref name="uid"/> faces on the screen: its world rotation, grid turns included, and the eye's.
    /// </summary>
    public Direction GetScreenDirection(EntityUid uid)
    {
        return (_transformSystem.GetWorldRotation(uid) + _eyeManager.CurrentEye.Rotation).GetCardinalDir();
    }

    /// <summary>
    ///     Has <paramref name="uid"/>'s depth refreshed, from now on, whenever the way it faces on the screen changes: its
    ///         own turning, its grid's, or the eye's, none of which a contributor can watch for itself with one event.
    ///         The change is also raised on it as <see cref="KsScreenFacingChangedEvent"/>.
    /// </summary>
    public void EnsureScreenFacing(EntityUid uid)
    {
        if (!HasComp<KsScreenFacingDrawDepthComponent>(uid))
            AddComp(uid, new KsScreenFacingDrawDepthComponent { Direction = GetScreenDirection(uid) });
    }

    public override void FrameUpdate(float frameTime)
    {
        var query = EntityQueryEnumerator<KsScreenFacingDrawDepthComponent>();
        while (query.MoveNext(out var uid, out var facingComponent))
        {
            var direction = GetScreenDirection(uid);
            if (direction == facingComponent.Direction)
                continue;

            facingComponent.Direction = direction;
            Refresh(uid);

            var facingChangedEvent = new KsScreenFacingChangedEvent();
            RaiseLocalEvent(uid, ref facingChangedEvent);
        }
    }

    /// <summary>
    ///     Works out the depth <paramref name="entity"/> is drawn at from its contributors and puts the sprite there. The
    ///         depth it has now, if it isn't the one set here, is taken as the base.
    /// </summary>
    public void Refresh(Entity<SpriteComponent?> entity)
    {
        if (!_spriteQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false) || TerminatingOrDeleted(entity))
            return;

        var spriteComponent = entity.Comp;
        var drawDepthComponent = _drawDepthQuery.CompOrNull(entity);
        var baseDepth = drawDepthComponent != null && spriteComponent.DrawDepth == drawDepthComponent.AppliedDrawDepth
            ? drawDepthComponent.BaseDrawDepth
            : spriteComponent.DrawDepth;

        var getDepthEvent = new KsGetDrawDepthEvent(baseDepth);
        RaiseLocalEvent(entity.Owner, ref getDepthEvent);
        var depth = getDepthEvent.Resolve();

        var depthBefore = spriteComponent.DrawDepth;
        if (depth == baseDepth)
        {
            if (drawDepthComponent != null)
            {
                _spriteSystem.SetDrawDepth((entity.Owner, spriteComponent), baseDepth);
                RemComp(entity.Owner, drawDepthComponent);
            }
        }
        else
        {
            drawDepthComponent ??= AddComp<KsDrawDepthComponent>(entity.Owner);
            drawDepthComponent.BaseDrawDepth = baseDepth;
            drawDepthComponent.AppliedDrawDepth = depth;
            _spriteSystem.SetDrawDepth((entity.Owner, spriteComponent), depth);
        }

        if (spriteComponent.DrawDepth != depthBefore)
        {
            var changedEvent = new KsDrawDepthChangedEvent();
            RaiseLocalEvent(entity.Owner, ref changedEvent);
        }
    }
}

/// <summary>
///     Takes the contributors' depth off a sprite before the appearance handlers that save and restore draw depths look at
///         it, so they see its base depth; a contributor lays its own again after them (<see cref="KsDrawDepthSystem"/>).
/// </summary>
/// <remarks>
///     A system of its own because one system's subscriptions to an event must all be ordered alike, and this one runs
///         before <see cref="DamageStateVisualizerSystem"/> and <see cref="KsDownedDrawDepthSystem"/>, while the
///         contributors run after them.
/// </remarks>
public sealed partial class KsDrawDepthBaseSystem : EntitySystem
{
    [Dependency] private SpriteSystem _spriteSystem = default!;

    [SubscribeLocalEvent(before: [typeof(DamageStateVisualizerSystem), typeof(KsDownedDrawDepthSystem)])]
    private void OnAppearanceChange(Entity<KsDrawDepthComponent> entity, ref AppearanceChangeEvent args)
    {
        if (args.Sprite is not { } spriteComponent || spriteComponent.DrawDepth != entity.Comp.AppliedDrawDepth)
            return;

        _spriteSystem.SetDrawDepth((entity.Owner, spriteComponent), entity.Comp.BaseDrawDepth);
    }
}

/// <summary>
///     On an entity drawn at other than its base depth, on this client: the depth it would have otherwise, and the one it
///         is drawn at.
/// </summary>
[RegisterComponent, Access(typeof(KsDrawDepthSystem), typeof(KsDrawDepthBaseSystem))]
public sealed partial class KsDrawDepthComponent : Component
{
    [ViewVariables(VVAccess.ReadOnly)]
    public int BaseDrawDepth;

    [ViewVariables(VVAccess.ReadOnly)]
    public int AppliedDrawDepth;
}

/// <summary>
///     Raised on an entity by <see cref="KsDrawDepthSystem.Refresh"/> to ask what its contributors want. Handlers only
///         narrow it, so the order they run in doesn't matter.
/// </summary>
[ByRefEvent]
public record struct KsGetDrawDepthEvent(int BaseDrawDepth)
{
    /// <summary>
    ///     The highest depth the sprite may have, if any contributor set one: drawn under something.
    /// </summary>
    public int? Ceiling { get; private set; }

    /// <summary>
    ///     The lowest depth the sprite may have, if any contributor set one: drawn over something. Wins over the ceiling,
    ///         since a sprite that can't be seen is worse than one that is over what it should be under.
    /// </summary>
    public int? Floor { get; private set; }

    public void LimitBelow(int depth)
    {
        Ceiling = Ceiling == null ? depth : Math.Min(Ceiling.Value, depth);
    }

    public void RaiseTo(int depth)
    {
        Floor = Floor == null ? depth : Math.Max(Floor.Value, depth);
    }

    public readonly int Resolve()
    {
        var depth = Ceiling == null ? BaseDrawDepth : Math.Min(BaseDrawDepth, Ceiling.Value);
        return Floor == null ? depth : Math.Max(depth, Floor.Value);
    }
}

/// <summary>
///     Raised on an entity after <see cref="KsDrawDepthSystem.Refresh"/> moved its sprite, for whatever is drawn relative
///         to it (the entities buckled to it).
/// </summary>
[ByRefEvent]
public record struct KsDrawDepthChangedEvent;

/// <summary>
///     On an entity whose contributors depend on which way it faces on the screen (<see cref="KsDrawDepthSystem.EnsureScreenFacing"/>):
///         the way it faced when they were last asked.
/// </summary>
[RegisterComponent, Access(typeof(KsDrawDepthSystem))]
public sealed partial class KsScreenFacingDrawDepthComponent : Component
{
    [ViewVariables(VVAccess.ReadOnly)]
    public Direction Direction;
}

/// <summary>
///     Raised on an entity by <see cref="KsDrawDepthSystem"/> after the way it faces on the screen changed and its own
///         depth was refreshed, for whatever is drawn relative to it (the entities buckled to it).
/// </summary>
[ByRefEvent]
public record struct KsScreenFacingChangedEvent;
