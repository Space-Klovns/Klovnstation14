using Robust.Shared.Audio;

namespace Content.Server._KS14.Extraction.Announcements;

/// <summary>
///     How one of the raid facility's announcements looks and sounds. A field left unset is the announcer's own
///         (<see cref="KsRaidAnnouncerComponent.Sound"/>, <see cref="KsRaidAnnouncerComponent.Color"/>, upstream's
///         announcement volume).
/// </summary>
[DataDefinition]
public sealed partial class KsRaidAnnouncementStyle
{
    [DataField]
    public SoundSpecifier? Sound;

    /// <summary>
    ///     Tints the announcement's line in everyone's chat.
    /// </summary>
    [DataField]
    public Color? Color;

    /// <summary>
    ///     In decibels.
    /// </summary>
    [DataField]
    public float? Volume;
}
