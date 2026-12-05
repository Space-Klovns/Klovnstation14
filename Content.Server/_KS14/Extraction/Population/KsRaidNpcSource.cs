using Content.Shared._KS14.Extraction.Themes;

namespace Content.Server._KS14.Extraction.Population;

/// <summary>
///     Where a room's NPCs, or a group's arrivals, are drawn from: a zone's own population or its strays.
/// </summary>
/// <param name="Npcs">The entries picked from by weight.</param>
/// <param name="Budget">What one room's NPCs may cost together.</param>
/// <param name="Reinforcement">How the population is topped up; null if it is not.</param>
/// <param name="Strays">Whether this is a zone's <see cref="KsRaidZone.Strays"/>.</param>
public sealed record KsRaidNpcSource(
    List<KsRaidNpcEntry> Npcs,
    float Budget,
    KsRaidZoneReinforcement? Reinforcement,
    bool Strays)
{
    public static KsRaidNpcSource OfZone(KsRaidZone zone)
    {
        return new KsRaidNpcSource(zone.Npcs, zone.NpcBudgetPerRoom, zone.Reinforcement, Strays: false);
    }

    public static KsRaidNpcSource OfStrays(KsRaidZoneStrays strays)
    {
        return new KsRaidNpcSource(strays.Npcs, strays.NpcBudgetPerRoom, strays.Reinforcement, Strays: true);
    }

    /// <summary>
    ///     What <paramref name="group"/> is planned and topped up from.
    /// </summary>
    public static KsRaidNpcSource Of(KsRaidThemePrototype theme, KsRaidReinforcementGroup group)
    {
        var zone = theme.Zones[group.Zone];
        return group.Strays && zone.Strays is { } strays ? OfStrays(strays) : OfZone(zone);
    }
}
