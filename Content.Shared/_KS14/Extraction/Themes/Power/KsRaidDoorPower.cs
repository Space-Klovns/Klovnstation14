namespace Content.Shared._KS14.Extraction.Themes.Power;

/// <summary>
///     What powers a zone's airlocks on a raid map with power (<see cref="KsRaidZone.DoorPower"/>).
/// </summary>
public enum KsRaidDoorPower : byte
{
    /// <summary>
    ///     Left as the atlas and its cables have them: no source on the cable, so unpowered, unless an atlas APC or
    ///         generator stands on it; with <see cref="KsRaidPowerSettings.JoinNetwork"/>, on the plant's network.
    /// </summary>
    Unchanged,

    /// <summary>
    ///     On the low-voltage network, so powered exactly while the plant's generator runs; a door no cable reaches is
    ///         cabled to it. Needs <see cref="KsRaidPowerSettings.JoinNetwork"/>; without it the network has no source
    ///         of the plant's and the door is left as with <see cref="Unchanged"/>.
    /// </summary>
    Plant,

    /// <summary>
    ///     Powered with no cable and whatever the plant does.
    /// </summary>
    Always,
}
