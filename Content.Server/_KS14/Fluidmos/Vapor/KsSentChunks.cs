using Robust.Shared.Player;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._KS14.Fluidmos.Vapor;

/// <summary>
///     Which of the grids' chunks each player has, and how old theirs are, so that they are sent only what they don't have.
/// </summary>
/// <param name="getLastUpdate">When a chunk last changed.</param>
public sealed class KsSentChunks<TChunk>(Func<TChunk, GameTick> getLastUpdate) where TChunk : class
{
    private readonly Dictionary<ICommonSession, Dictionary<NetEntity, Dictionary<Vector2i, GameTick>>> _sent = new();

    /// <returns>Whether the grid still exists.</returns>
    public delegate bool TryGetChunks(NetEntity gridNetEntity, out Dictionary<Vector2i, TChunk>? chunks);

    public bool IsEmpty => _sent.Count == 0;

    /// <summary>
    ///     For a player who has nothing anymore.
    /// </summary>
    public void Forget(ICommonSession session)
    {
        _sent.Remove(session);
    }

    /// <summary>
    ///     Adds those chunks in range that the player doesn't have as they are now, and takes them for sent.
    /// </summary>
    /// <param name="range">By grid, or null for everywhere.</param>
    public void CollectUpdated(
        ICommonSession session,
        NetEntity gridNetEntity,
        Dictionary<Vector2i, TChunk> chunks,
        Dictionary<NetEntity, HashSet<Vector2i>>? range,
        Dictionary<NetEntity, List<TChunk>> updated)
    {
        foreach (var (index, chunk) in chunks)
        {
            if (!InRange(range, gridNetEntity, index))
                continue;

            var sentChunks = _sent.GetOrNew(session).GetOrNew(gridNetEntity);
            var lastUpdate = getLastUpdate(chunk);
            if (sentChunks.TryGetValue(index, out var sentUpdate) && sentUpdate == lastUpdate)
                continue;

            sentChunks[index] = lastUpdate;
            updated.GetOrNew(gridNetEntity).Add(chunk);
        }
    }

    /// <summary>
    ///     Forgets those chunks the player has that are gone or out of range.
    /// </summary>
    /// <param name="removed">Has them added, if the player is to be told.</param>
    public void CollectRemoved(
        ICommonSession session,
        TryGetChunks tryGetChunks,
        Dictionary<NetEntity, HashSet<Vector2i>>? range,
        Dictionary<NetEntity, List<Vector2i>>? removed)
    {
        if (!_sent.TryGetValue(session, out var sent))
            return;

        foreach (var (gridNetEntity, sentChunks) in sent)
        {
            if (!tryGetChunks(gridNetEntity, out var chunks))
            {
                sent.Remove(gridNetEntity);
                continue;
            }

            foreach (var index in sentChunks.Keys)
            {
                if (chunks?.ContainsKey(index) == true && InRange(range, gridNetEntity, index))
                    continue;

                sentChunks.Remove(index);
                removed?.GetOrNew(gridNetEntity).Add(index);
            }

            if (sentChunks.Count == 0)
                sent.Remove(gridNetEntity);
        }

        if (sent.Count == 0)
            _sent.Remove(session);
    }

    private static bool InRange(Dictionary<NetEntity, HashSet<Vector2i>>? range, NetEntity gridNetEntity, Vector2i index)
    {
        return range == null || range.TryGetValue(gridNetEntity, out var indices) && indices.Contains(index);
    }
}
