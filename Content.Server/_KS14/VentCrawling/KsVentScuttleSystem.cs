using Content.Shared._KS14.VentCrawling;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;

namespace Content.Server._KS14.VentCrawling;

/// <summary>
/// Lets those above hear someone moving through the pipes.
/// </summary>
public sealed partial class KsVentScuttleSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private KsVentCrawlingSystem _crawlingSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<KsVentScuttleComponent, KsVentCrawlingComponent, KsVentMapComponent, KsVentCrawlerComponent>();
        while (query.MoveNext(out var uid, out var scuttleComponent, out var crawlingComponent, out var mapComponent, out var crawlerComponent))
        {
            if (_gameTiming.CurTime < scuttleComponent.NextSound)
                continue;

            _crawlingSystem.GetLocation((uid, crawlingComponent, mapComponent), out var resting);
            if (resting)
                continue;

            scuttleComponent.NextSound = _gameTiming.CurTime + crawlerComponent.ScuttleInterval;
            // On the grid: what is attached to the crawler is as hidden as they are.
            _audioSystem.PlayPvs(crawlerComponent.ScuttleSound, _crawlingSystem.GetCoordinatesAbove(uid));
        }
    }

    [SubscribeLocalEvent]
    private void OnCrawlingStartup(Entity<KsVentCrawlingComponent> entity, ref ComponentStartup args)
        => EnsureComp<KsVentScuttleComponent>(entity);

    [SubscribeLocalEvent]
    private void OnCrawlingShutdown(Entity<KsVentCrawlingComponent> entity, ref ComponentShutdown args)
        => RemCompDeferred<KsVentScuttleComponent>(entity);
}
