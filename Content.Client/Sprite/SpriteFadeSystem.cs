using System.Numerics; // KS14
using Content.Client.Clickable; // KS14
using Content.Client.Gameplay;
using Robust.Client.ComponentTrees; // KS14
using Content.Shared.Sprite;
using Robust.Client.GameObjects;
using Robust.Client.Graphics; // KS14
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.State;
using Robust.Client.UserInterface.CustomControls;
using Robust.Client.UserInterface;
using Robust.Shared.Graphics; // KS14
using Robust.Shared.Map;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Physics;

namespace Content.Client.Sprite;

public sealed partial class SpriteFadeSystem : EntitySystem
{
    /*
     * If the player entity is obstructed under the specified components then it will drop the alpha for that entity
     * so the player is still visible.
     */

    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private IStateManager _stateManager = default!;
    [Dependency] private FixtureSystem _fixtures = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private IUserInterfaceManager _uiManager = default!;
    [Dependency] private IInputManager _inputManager = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;
    [Dependency] private EntityQuery<SpriteFadeComponent> _fadeQuery = default!;
    [Dependency] private EntityQuery<FadingSpriteComponent> _fadingQuery = default!;
    [Dependency] private EntityQuery<FixturesComponent> _fixturesQuery = default!;

    private List<(MapCoordinates Point, bool ExcludeBoundingBox)> _points = new();

    private readonly HashSet<FadingSpriteComponent> _comps = new();

    // KS14 start: only what can fade is click-tested, see KsFadeAt
    [Dependency] private IEyeManager _ksEyeManager = default!;
    [Dependency] private SpriteTreeSystem _ksSpriteTree = default!;
    [Dependency] private ClickableSystem _ksClickable = default!;
    [Dependency] private EntityQuery<ClickableComponent> _ksClickableQuery = default!;

    private readonly List<Entity<SpriteComponent, TransformComponent>> _ksFound = new();
    // KS14 end

    private const float TargetAlpha = 0.4f;
    private const float ChangeRate = 1f;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<FadingSpriteComponent, ComponentShutdown>(OnFadingShutdown);
    }

    private void OnFadingShutdown(EntityUid uid, FadingSpriteComponent component, ref ComponentShutdown args)
    {
        if (MetaData(uid).EntityLifeStage >= EntityLifeStage.Terminating || !TryComp<SpriteComponent>(uid, out var sprite))
            return;

        _sprite.SetColor((uid, sprite), sprite.Color.WithAlpha(component.OriginalAlpha));
    }

    /// <summary>
    ///     Adds sprites to the fade set, and brings their alpha downwards
    /// </summary>
    private void FadeIn(float change)
    {
        var player = _playerManager.LocalEntity;
        // ExcludeBoundingBox is set if we don't want to fade this sprite within the collision bounding boxes for the given POI
        _points.Clear();

        if (_uiManager.CurrentlyHovered is IViewportControl vp
            && _inputManager.MouseScreenPosition.IsValid)
        {
            _points.Add((vp.PixelToMap(_inputManager.MouseScreenPosition.Position), true));
        }

        if (TryComp(player, out TransformComponent? playerXform))
        {
            _points.Add((_transform.GetMapCoordinates(_playerManager.LocalEntity!.Value, xform: playerXform), false));
        }

        if (_stateManager.CurrentState is GameplayState /* KS14: state no longer used */ && _spriteQuery.TryGetComponent(player, out var playerSprite))
        {
            foreach (var (mapPos, excludeBB) in _points)
            {
                // KS14 start: GetClickableEntities click-tested every sprite here, then all but a few were dropped
                var eye = _ksEyeManager.CurrentEye;
                KsFadeAt(mapPos, mapPos, eye, excludeBB, change, player.Value, playerSprite.DrawDepth);

                // Past the edge of a wrapping planet, what is drawn stands one planet's width across, so look there
                //      too, as GetClickableEntities does.
                if (!Content.Client._KS14.Planet.KsPlanetWrapClick.TryWrap(EntityManager, mapPos, out var wrapped))
                    continue;

                var wrappedEye = new Robust.Shared.Graphics.Eye
                {
                    Position = new MapCoordinates(eye.Position.Position + (wrapped.Position - mapPos.Position), eye.Position.MapId),
                    Rotation = eye.Rotation,
                    Scale = eye.Scale,
                };
                KsFadeAt(wrapped, mapPos, wrappedEye, excludeBB, change, player.Value, playerSprite.DrawDepth);
                // KS14 end
            }
        }
    }

    // KS14 start: the body of the loop over GetClickableEntities, with the cheap tests before the click test
    /// <param name="clickPos">Where to look for sprites.</param>
    /// <param name="mapPos">The point itself, which differs from <paramref name="clickPos"/> across a planet's edge.</param>
    private void KsFadeAt(MapCoordinates clickPos,
        MapCoordinates mapPos,
        IEye eye,
        bool excludeBB,
        float change,
        EntityUid player,
        int playerDrawDepth)
    {
        _ksFound.Clear();
        _ksSpriteTree.QueryAabb(_ksFound, clickPos.MapId, Box2.CenteredAround(clickPos.Position, Vector2.One));

        foreach (var found in _ksFound)
        {
            var ent = found.Owner;
            var sprite = found.Comp1;

            if (ent == player ||
                !_fadeQuery.HasComponent(ent) ||
                sprite.DrawDepth < playerDrawDepth ||
                !_ksClickableQuery.TryGetComponent(ent, out var clickable) ||
                !_ksClickable.CheckClick((ent, clickable, sprite, found.Comp2), clickPos.Position, eye, false, out _, out _, out _))
            {
                continue;
            }

            // If it intersects a fixture ignore it.
            if (excludeBB && _fixturesQuery.TryComp(ent, out var body))
            {
                var transform = _physics.GetPhysicsTransform(ent);
                var collided = false;

                foreach (var fixture in body.Fixtures.Values)
                {
                    if (!fixture.Hard)
                        continue;

                    if (_fixtures.TestPoint(fixture.Shape, transform, mapPos.Position))
                    {
                        collided = true;
                        break;
                    }
                }

                // Check next entity
                if (collided)
                {
                    continue;
                }
            }

            if (!_fadingQuery.TryComp(ent, out var fading))
            {
                fading = AddComp<FadingSpriteComponent>(ent);
                fading.OriginalAlpha = sprite.Color.A;
            }

            _comps.Add(fading);
            var newColor = Math.Max(sprite.Color.A - change, TargetAlpha);

            if (!sprite.Color.A.Equals(newColor))
            {
                _sprite.SetColor((ent, sprite), sprite.Color.WithAlpha(newColor));
            }
        }
    }
    // KS14 end

    /// <summary>
    ///     Bring sprites back up to their original alpha if they aren't in the fade set, and removes their fade component when done
    /// </summary>
    private void FadeOut(float change)
    {
        var query = AllEntityQuery<FadingSpriteComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (_comps.Contains(comp))
                continue;

            if (!_spriteQuery.TryGetComponent(uid, out var sprite))
                continue;

            var newColor = Math.Min(sprite.Color.A + change, comp.OriginalAlpha);

            if (!newColor.Equals(sprite.Color.A))
            {
                _sprite.SetColor((uid, sprite), sprite.Color.WithAlpha(newColor));
            }
            else
            {
                RemCompDeferred<FadingSpriteComponent>(uid);
            }
        }
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var change = ChangeRate * frameTime;

        FadeIn(change);
        FadeOut(change);

        _comps.Clear();
    }
}
