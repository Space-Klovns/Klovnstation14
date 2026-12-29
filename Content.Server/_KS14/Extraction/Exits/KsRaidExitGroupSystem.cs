namespace Content.Server._KS14.Extraction.Exits;

/// <summary>
///     Makes several extraction points one exit (<see cref="KsRaidExitGroupComponent"/>), whatever kind of point they are.
///         The raid's generation does it for every exit that is a room.
/// </summary>
public sealed partial class KsRaidExitGroupSystem : EntitySystem
{
    [Dependency] private EntityQuery<KsRaidExitGroupComponent> _exitGroupQuery = default!;

    /// <param name="mainUid">
    ///     The point the exit goes by; it need not be among <paramref name="pointUids"/>.
    /// </param>
    public void Group(EntityUid mainUid, IEnumerable<EntityUid> pointUids)
    {
        SetMain(mainUid, mainUid);
        foreach (var pointUid in pointUids)
            SetMain(pointUid, mainUid);
    }

    /// <summary>
    ///     The point standing for the exit this one belongs to: itself, for one that is an exit alone.
    /// </summary>
    public EntityUid GetMain(EntityUid pointUid)
    {
        return _exitGroupQuery.TryComp(pointUid, out var groupComponent) ? groupComponent.MainUid : pointUid;
    }

    private void SetMain(EntityUid pointUid, EntityUid mainUid)
    {
        EnsureComp<KsRaidExitGroupComponent>(pointUid).MainUid = mainUid;
    }
}
