using Robust.Shared.Audio;

namespace Content.Server._KS14.Extraction.Announcements;

/// <summary>
///     On the extraction rule: its raid facilities make announcements to everyone on the raid map, as this sender. A
///         rule without it makes none.
/// </summary>
[RegisterComponent, Access(typeof(KsRaidAnnouncementSystem))]
public sealed partial class KsRaidAnnouncerComponent : Component
{
    [DataField]
    public LocId Sender = "ks-extraction-announce-sender";

    /// <summary>
    ///     For an announcement whose style names no sound.
    /// </summary>
    [DataField]
    public SoundSpecifier? Sound = new SoundPathSpecifier("/Audio/_KS14/Announcements/announce_dig.ogg");

    [DataField]
    public Color? Color;

    /// <summary>
    ///     The style of each announcement, by the id of its message: every announcement the facility makes has its
    ///         place here. One missing, or a field of its style unset, is this announcer's own <see cref="Sound"/> and
    ///         <see cref="Color"/>.
    /// </summary>
    [DataField]
    public Dictionary<LocId, KsRaidAnnouncementStyle> Styles = new();

    /// <summary>
    ///     How long after a district's power announcement the same one for that district is held back: a relay
    ///         toggled over and over is announced once, not every time.
    /// </summary>
    [DataField]
    public TimeSpan DistrictCooldown = TimeSpan.FromSeconds(30);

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
