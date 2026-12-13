using Content.Server._KS14.Extraction.Generation;

namespace Content.Server._KS14.Extraction.Power;

/// <summary>
///     The districts of a raid's power grid, as numbers: the core, the belt, and a sector by its number (0 north-east, 1
///         north-west, 2 south-west, 3 south-east). Each district's bus channel follows from its number, the core's being
///         channel 0, the plain bus.
/// </summary>
public static class KsRaidDistricts
{
    public const int Core = -2;
    public const int Belt = -1;

    /// <summary>
    ///     Not a district: the area number of a tile outside the core and the belt on a map with no sectors.
    ///         <see cref="KsRaidTileSystem.GetArea"/> answers it; the grid files the tile under the core.
    /// </summary>
    public const int Outside = 4;

    private const int ChannelOffset = 2;

    /// <summary>
    ///     The bus channel of the plant's own bus, the core's: the channel the plant's injector feeds and a district's
    ///         relay is not on.
    /// </summary>
    public const int PlantChannel = Core + ChannelOffset;

    /// <summary>
    ///     The bus channel of <paramref name="district"/>: core 0, belt 1, sectors 2 to 5.
    /// </summary>
    public static int GetChannel(int district)
    {
        return district + ChannelOffset;
    }

    public static string GetName(int district)
    {
        return district switch
        {
            Core => "core",
            Belt => "belt",
            _ => $"sector {district}",
        };
    }

    /// <summary>
    ///     The key a locale file selects <paramref name="district"/>'s player-facing name by: <c>belt</c>, or
    ///         <c>sector-N</c> for sector N. The core has none, as its power has announcements of its own.
    /// </summary>
    public static string GetLocaleKey(int district)
    {
        return district == Belt ? "belt" : $"sector-{district}";
    }
}
