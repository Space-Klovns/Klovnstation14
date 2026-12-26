namespace Content.Server._KS14.Extraction.Power;

// Strips that need work and have nobody on it: looked over again when the generator comes on, and when a member is done
//      with its job, or one member would mend only the first of several.
public sealed partial class KsRaidRepairDispatchSystem
{
    /// <summary>
    ///     Raid maps a member was freed on since the last tick. Not looked over from the job's end itself, which comes
    ///         in the middle of loops over the jobs.
    /// </summary>
    private readonly HashSet<EntityUid> _raidMapsToLookOver = new();
    private readonly List<EntityUid> _raidMapsLookedOver = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_raidMapsToLookOver.Count == 0)
            return;

        _raidMapsLookedOver.Clear();
        _raidMapsLookedOver.AddRange(_raidMapsToLookOver);
        _raidMapsToLookOver.Clear();

        foreach (var raidMapUid in _raidMapsLookedOver)
        {
            DispatchWaitingStrips(raidMapUid);
        }
    }

    /// <summary>
    ///     Sends a member to each strip that needs work, while there are any free. Not with the generator off: a district
    ///         going dark sends the one for that, and one switched off from afar is not the crew's to switch back on.
    /// </summary>
    private void DispatchWaitingStrips(EntityUid raidMapUid)
    {
        if (!_gridQuery.TryComp(raidMapUid, out var gridComponent) || TryGetSwitchedOffGenerator(raidMapUid, out _))
            return;

        foreach (var strip in gridComponent.Strips.Values)
        {
            if (TryPickCrew(raidMapUid, strip.District, strip, out var crew))
                AssignJob(crew, raidMapUid, strip.District);
        }
    }
}
