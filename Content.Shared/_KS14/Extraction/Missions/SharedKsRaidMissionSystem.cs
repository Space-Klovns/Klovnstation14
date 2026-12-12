using Robust.Shared.Audio.Systems;

namespace Content.Shared._KS14.Extraction.Missions;

/// <summary>
///     Reads the missions a board shows and keeps its copy and its look in step. The server's
///         <c>KsRaidMissionSystem</c> decides what is posted; this is all a client or another shared system needs.
/// </summary>
public abstract partial class SharedKsRaidMissionSystem : EntitySystem
{
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;

    /// <summary>
    ///     The unclaimed missions on the board that <paramref name="predicate"/> accepts, with their index in the
    ///         board's list (which is the ledger's, so a claim names it).
    /// </summary>
    public void GetOpen(Entity<KsRaidMissionBoardComponent> board, Func<KsRaidMissionEntry, bool> predicate, List<(int Index, KsRaidMissionEntry Entry)> output)
    {
        for (var index = 0; index < board.Comp.Missions.Count; index++)
        {
            var entry = board.Comp.Missions[index];
            if (!entry.Claimed && predicate(entry))
                output.Add((index, entry));
        }
    }

    public int CountOpen(Entity<KsRaidMissionBoardComponent> board)
    {
        var open = 0;
        foreach (var entry in board.Comp.Missions)
        {
            if (!entry.Claimed)
                open++;
        }

        return open;
    }

    /// <summary>
    ///     Replaces the board's copy, so it matches <paramref name="missions"/> from now on, and shows the open count.
    ///         Server: the ledger's list is the only one there is.
    /// </summary>
    protected void SetMissions(Entity<KsRaidMissionBoardComponent> board, IReadOnlyList<KsRaidMissionEntry> missions)
    {
        board.Comp.Missions.Clear();
        foreach (var entry in missions)
        {
            board.Comp.Missions.Add(entry.Copy());
        }

        Dirty(board);
        _appearanceSystem.SetData(board.Owner, KsRaidMissionBoardVisuals.OpenCount, CountOpen(board));
    }

    protected void PlayPosted(Entity<KsRaidMissionBoardComponent> board)
    {
        _audioSystem.PlayPvs(board.Comp.PostedSound, board.Owner);
    }
}
