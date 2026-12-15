using System.Numerics;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Events;
using Content.Shared._KS14.FarSound;
using Content.Shared.Shuttles.Components;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Shuttles.FarSound;

/// <summary>
///     Far sounds for a shuttle spooling up for FTL and for one arriving. Both are static at where the shuttle was or
///     is, so the departure does not follow the shuttle into hyperspace, and both play on space maps too.
///     Players within reach of the normal FTL sounds are left out, as <see cref="FarSoundSystem"/> does.
/// </summary>
public sealed partial class KsFtlFarSoundSystem : EntitySystem
{
    [Dependency] private FarSoundSystem _farSoundSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityQuery<KsFtlFarSoundComponent> _ftlFarSoundQuery = default!;

    // The normal FTL sounds reach DefaultSoundRange past the hull's wider side (as SetGridAudio measures it); the
    //     far sound starts where they end.
    private static readonly FarSoundData DefaultDeparture = new()
    {
        Sound = new SoundPathSpecifier("/Audio/_KS14/Effects/Shuttle/ftl_depart_distant.ogg"),
        Range = new Vector2(SharedAudioSystem.DefaultSoundRange, 250f),
    };

    private static readonly FarSoundData DefaultArrival = new()
    {
        Sound = new SoundPathSpecifier("/Audio/_KS14/Effects/Shuttle/ftl_arrive_distant.ogg"),
        Range = new Vector2(SharedAudioSystem.DefaultSoundRange, 250f),
    };

    [SubscribeLocalEvent]
    private void OnFtlStartup(Entity<FTLComponent> entity, ref ComponentStartup args)
    {
        PlayFor(entity.Owner, departure: true);
    }

    [SubscribeLocalEvent]
    private void OnFtlCompleted(ref FTLCompletedEvent args)
    {
        PlayFor(args.Entity, departure: false);
    }

    private void PlayFor(EntityUid shuttleUid, bool departure)
    {
        if (!TryComp<MapGridComponent>(shuttleUid, out var gridComponent) ||
            Transform(shuttleUid).MapUid is not { })
            return;

        _ftlFarSoundQuery.TryComp(shuttleUid, out var overrideComponent);
        if (overrideComponent is { Silent: true })
            return;

        var data = (departure ? overrideComponent?.Departure : overrideComponent?.Arrival)
                   ?? (departure ? DefaultDeparture : DefaultArrival);

        var (worldPosition, worldRotation) = _transformSystem.GetWorldPositionRotation(shuttleUid);
        var localBounds = gridComponent.LocalAABB;
        var centre = worldPosition + worldRotation.RotateVec(localBounds.Center);
        var extents = localBounds.Extents;
        var radius = MathF.Max(extents.X, extents.Y);

        _farSoundSystem.PlayFarSound(
            new MapCoordinates(centre, Transform(shuttleUid).MapID),
            data,
            rangeOffset: radius,
            allowInSpace: true);
    }
}
