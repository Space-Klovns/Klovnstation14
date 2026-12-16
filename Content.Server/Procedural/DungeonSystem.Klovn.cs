// Same-folder partial of DungeonSystem (CONTRIBUTING §3).
namespace Content.Server.Procedural;

public sealed partial class DungeonSystem
{
    /// <summary>
    /// Generation jobs that have not finished yet. Returns to 0 once every job has completed.
    /// </summary>
    public int KsActiveJobCount => _dungeonJobs.Count;

    private void KsPruneFinishedJobs()
    {
        if (_dungeonJobs.Count == 0)
            return;

        List<DungeonJob.DungeonJob>? finished = null;

        foreach (var job in _dungeonJobs.Keys)
        {
            if (!job.AsTask.IsCompleted)
                continue;

            finished ??= new();
            finished.Add(job);
        }

        if (finished == null)
            return;

        foreach (var job in finished)
        {
            if (_dungeonJobs.Remove(job, out var token))
                token.Dispose();
        }
    }
}
