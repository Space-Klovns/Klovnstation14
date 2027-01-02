using Content.Shared._KS14.Hallucinations;
using Content.Shared._KS14.Hallucinations.Kinds;
using Content.Shared._KS14.Sprite;
using Robust.Client.Player;
using Robust.Shared.Spawners;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Hallucinations;

/// <summary>
///     The figures only this player sees: spawning them, turning them and making them go.
/// </summary>
public sealed partial class KsFigureHallucinationSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private KsHallucinationPlacementSystem _placementSystem = default!;
    [Dependency] private KsPrivateHallucinationSystem _privateHallucinationSystem = default!;
    [Dependency] private KsSoundHallucinationSystem _soundSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    private static readonly TimeSpan FadeDuration = TimeSpan.FromSeconds(0.5);

    public override void Initialize()
    {
        base.Initialize();
        UpdatesOutsidePrediction = true;
    }

    [SubscribeLocalEvent]
    private void OnPlayFigure(ref KsPlayHallucinationEvent<KsFigureHallucination> args)
    {
        TrySpawnFigure(args.Kind, out _);
    }

    /// <summary>
    ///     Spawns <paramref name="figure"/> around the player, if there is room for it.
    /// </summary>
    public bool TrySpawnFigure(KsFigureHallucination figure, out EntityUid figureUid)
    {
        figureUid = default;
        if (_playerManager.LocalEntity is not { } playerUid ||
            !_placementSystem.TryFindPosition(playerUid, figure.Placement, out var coordinates))
            return false;

        figureUid = SpawnAttachedTo(figure.Figure, coordinates);
        _privateHallucinationSystem.Track(figureUid, playerUid);
        FadeAfter(figureUid, figure.Lifetime);

        if (TryComp<KsPrivateFigureComponent>(figureUid, out var figureComponent) && figureComponent.FacePlayer)
            Face(figureUid, playerUid);

        if (figure.Sound is { } sound)
            _soundSystem.Play(sound, playerUid, coordinates);

        return true;
    }

    /// <summary>
    ///     Fades a figure out now rather than at the end of its lifetime. Nothing happens if it is already fading.
    /// </summary>
    public void Vanish(EntityUid figureUid)
    {
        if (EnsureComp<KsSpriteFadeOutComponent>(figureUid).FadeStartTime <= _gameTiming.CurTime)
            return;

        FadeAfter(figureUid, FadeDuration);
    }

    /// <summary>
    ///     Deletes a figure once <paramref name="lifetime"/> is over, fading it out over the end of that.
    /// </summary>
    private void FadeAfter(EntityUid figureUid, TimeSpan lifetime)
    {
        var fadeDuration = lifetime < FadeDuration ? lifetime : FadeDuration;
        var fadeComponent = EnsureComp<KsSpriteFadeOutComponent>(figureUid);
        fadeComponent.FadeDuration = fadeDuration;
        fadeComponent.FadeStartTime = _gameTiming.CurTime + lifetime - fadeDuration;
        EnsureComp<TimedDespawnComponent>(figureUid).Lifetime = (float)lifetime.TotalSeconds;
    }

    private void Face(EntityUid figureUid, EntityUid playerUid)
    {
        var direction = _transformSystem.GetWorldPosition(playerUid) - _transformSystem.GetWorldPosition(figureUid);
        _transformSystem.SetWorldRotation(figureUid, direction.ToWorldAngle());
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_playerManager.LocalEntity is not { } playerUid)
            return;

        var playerPosition = _transformSystem.GetMapCoordinates(playerUid);

        var query = EntityQueryEnumerator<KsPrivateFigureComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var figureComponent, out var transformComponent))
        {
            if (transformComponent.MapID != playerPosition.MapId)
                continue;

            if (figureComponent.FacePlayer)
                Face(uid, playerUid);

            var distance = (_transformSystem.GetWorldPosition(transformComponent) - playerPosition.Position).Length();
            if (distance <= figureComponent.VanishWithin)
                Vanish(uid);
        }
    }
}
