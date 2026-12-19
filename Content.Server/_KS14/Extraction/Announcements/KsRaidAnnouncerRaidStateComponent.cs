namespace Content.Server._KS14.Extraction.Announcements;

/// <summary>
///     On a raid map whose rule has a <see cref="KsRaidAnnouncerComponent"/>: what the district power announcements
///         remember of this raid. Made when the raid starts, so none of it outlives the raid.
/// </summary>
[RegisterComponent, Access(typeof(KsRaidAnnouncementSystem))]
public sealed partial class KsRaidAnnouncerRaidStateComponent : Component
{
    /// <summary>
    ///     When each district's announcement of going down (false) or coming back (true) may next be made.
    /// </summary>
    [ViewVariables]
    public Dictionary<(int District, bool Powered), TimeSpan> DistrictNextAnnounce = new();

    /// <summary>
    ///     The districts that were live as the plant went down and have not come back since: their power follows the
    ///         plant's down the trunk and up again, so the plant's announcements cover them.
    /// </summary>
    [ViewVariables]
    public HashSet<int> DistrictsFollowingPlant = new();
}
