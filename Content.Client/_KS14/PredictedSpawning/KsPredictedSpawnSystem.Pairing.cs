using System.Numerics;
using Content.Shared._KS14.PredictedSpawning;
using Robust.Shared.Map;

namespace Content.Client._KS14.PredictedSpawning;

public sealed partial class KsPredictedSpawnSystem
{
    /// <summary>
    ///     How far, in metres, a server copy may be from a kept copy for the two to be matched as one spawn.
    /// </summary>
    private const float MaxPairDistance = 4f;

    /// <summary>
    ///     Server copies hidden here that are not matched to a kept copy yet.
    /// </summary>
    private readonly HashSet<EntityUid> _unpairedServerCopies = new();

    /// <summary>
    ///     A pairing of a newly arrived server copy with one of this client's shots: a live kept copy, or one already
    ///         gone (<see cref="_goneShots"/>). Lower ranks pair first, then shorter distances.
    /// </summary>
    private readonly List<(int Rank, float Distance, EntityUid ServerUid, EntityUid? KeptUid, GoneShot? Gone)> _pairCandidates = new();

    /// <summary>
    ///     Matches each newly arrived server copy to this client's copy of the same shot. The two were spawned on the
    ///         same tick, the input's, so a copy of the same prototype and spawn tick is the one; when several share
    ///         it (a shotgun's pellets), the one counted the same (<see cref="KsPredictedSpawnComponent.ShotOrdinal"/>),
    ///         or failing that the nearest to where the server copy is now. A copy already gone (it hit
    ///         before its server copy arrived) still takes its own server copy. Otherwise that server copy would be
    ///         matched to the next shot's live copy, and delete it when it hit.
    ///
    ///     If no copy shares its tick (the server took the input late), the nearest unmatched live copy of the same
    ///         prototype spawned before it is taken instead.
    /// </summary>
    private void PairServerCopies()
    {
        _pairCandidates.Clear();
        foreach (var serverUid in _unpairedServerCopies)
        {
            CollectPairCandidates(serverUid);
        }

        _pairCandidates.Sort((first, second) => first.Rank != second.Rank
            ? first.Rank.CompareTo(second.Rank)
            : first.Distance.CompareTo(second.Distance));
        foreach (var (_, _, serverUid, keptUid, gone) in _pairCandidates)
        {
            if (!_unpairedServerCopies.Contains(serverUid) || !TryPair(serverUid, keptUid, gone))
                continue;

            _unpairedServerCopies.Remove(serverUid);

            // Reflected before it was matched.
            if (TryComp(serverUid, out KsPredictedSpawnComponent? serverComponent))
                TakeOverIfReflected((serverUid, serverComponent));
        }
    }

    /// <summary>
    ///     Adds every shot that <paramref name="serverUid"/> could be the server copy of to <see cref="_pairCandidates"/>.
    /// </summary>
    private void CollectPairCandidates(EntityUid serverUid)
    {
        if (!TryGetServerCopyMotion(serverUid, out var serverCoordinates, out _) ||
            !TryComp(serverUid, out KsPredictedSpawnComponent? serverComponent))
            return;

        var serverOrdinal = serverComponent.ShotOrdinal;
        int SameTickRank(int shotOrdinal) => shotOrdinal == serverOrdinal ? 0 : 1;

        var serverPrototype = MetaData(serverUid).EntityPrototype;
        var keptEnumerator = EntityQueryEnumerator<KsKeptPredictedSpawnComponent, MetaDataComponent>();
        while (keptEnumerator.MoveNext(out var keptUid, out var keptComponent, out var keptMetaDataComponent))
        {
            if (keptComponent.ServerCopy != null ||
                keptComponent.ServerCopyNetEntity != null ||
                keptComponent.DeletionDeferred ||
                keptMetaDataComponent.EntityPrototype != serverPrototype)
                continue;

            var keptCoordinates = _transformSystem.GetMapCoordinates(keptUid);
            if (keptCoordinates.MapId != serverCoordinates.MapId)
                continue;

            var distance = Vector2.Distance(keptCoordinates.Position, serverCoordinates.Position);
            if (keptComponent.SpawnTick == serverComponent.SpawnTick)
                _pairCandidates.Add((SameTickRank(keptComponent.ShotOrdinal), distance, serverUid, keptUid, null));
            else if (keptComponent.SpawnTick < serverComponent.SpawnTick && distance <= MaxPairDistance)
                _pairCandidates.Add((2, distance, serverUid, keptUid, null));
        }

        foreach (var gone in _goneShots)
        {
            if (gone.ServerCopyNetEntity != null ||
                gone.SpawnTick != serverComponent.SpawnTick ||
                gone.Prototype != serverPrototype?.ID)
                continue;

            _pairCandidates.Add((SameTickRank(gone.ShotOrdinal), DistanceOrMax(gone.Coordinates, serverCoordinates), serverUid, null, gone));
        }
    }

    /// <summary>
    ///     Matches a server copy to the shot it was paired with, unless that shot already has one.
    /// </summary>
    private bool TryPair(EntityUid serverUid, EntityUid? keptUid, GoneShot? gone)
    {
        if (keptUid is { } liveUid)
        {
            var keptComponent = _keptQuery.GetComponent(liveUid);
            if (keptComponent.ServerCopy != null || keptComponent.ServerCopyNetEntity != null)
                return false;

            keptComponent.ServerCopy = serverUid;
            keptComponent.ServerCopyNetEntity = GetNetEntity(serverUid);

            // Released before it was matched.
            if (CompOrNull<KsPredictedSpawnComponent>(serverUid) is { Released: true })
                keptComponent.DeletionDeferred = true;

            return true;
        }

        if (gone is not { ServerCopyNetEntity: null })
            return false;

        gone.ServerCopyNetEntity = GetNetEntity(serverUid);
        return true;
    }

    private static float DistanceOrMax(MapCoordinates first, MapCoordinates second)
    {
        return first.MapId == second.MapId ? Vector2.Distance(first.Position, second.Position) : float.MaxValue;
    }
}
