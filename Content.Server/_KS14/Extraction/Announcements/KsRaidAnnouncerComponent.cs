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
    ///     For an announcement that names no sound of its own.
    /// </summary>
    [DataField]
    public SoundSpecifier? Sound = new SoundPathSpecifier("/Audio/_KS14/Announcements/announce_dig.ogg");

    [DataField]
    public Color? Color;
}
