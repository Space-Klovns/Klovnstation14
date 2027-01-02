using System.Numerics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.SpawnPicker;

/// <summary>
/// What a caller of <see cref="KsSpawnPickerSystem"/> wants a place for.
/// </summary>
/// <param name="Settings">The numbers to judge places with.</param>
/// <param name="IsCrew">Whether a living, player-controlled mob is one to keep away from.</param>
/// <param name="Suggestions">Tiles a mapper marked. They add score and skip no rule.</param>
public readonly record struct KsSpawnRequest(
    KsSpawnPickerSettings Settings,
    Func<EntityUid, bool> IsCrew,
    List<Vector2i> Suggestions);

/// <summary>
/// What a place must satisfy to be usable.
/// </summary>
public readonly record struct KsSpawnRules(float MinCrewDistance, float SightRange, bool AllowSecure, bool AllowBadAir);

/// <summary>
/// How much had to be given up to find a place, strictest first. Each step keeps what the one before gave up.
/// </summary>
public enum KsSpawnTier : byte
{
    Full,
    NearCrew,
    Secure,
    AnyAir,

    /// <summary>
    /// Crew may be near and see the place. Only tried for a caller that must have one.
    /// </summary>
    Anywhere,
}

public enum KsSpawnRefusal : byte
{
    Blocked,
    Secure,
    Crew,
    BadAir,
}

public readonly record struct KsSpawnPick(EntityCoordinates Coordinates, KsSpawnTier Tier);

// What one search knows about a grid, gathered once and read for every candidate.
internal sealed record KsSpawnSurvey(
    Entity<MapGridComponent> Grid,
    EntityUid MapUid,
    KsSpawnRequest Request,
    Lazy<KsSpawnTiles> Tiles,
    List<Vector2> Crew,
    List<Vector2i> Vents)
{
    public HashSet<Vector2i> Floor => Tiles.Value.Floor;
    public HashSet<Vector2i> Reachable => Tiles.Value.Reachable;
}

internal readonly record struct KsSpawnTiles(HashSet<Vector2i> Floor, HashSet<Vector2i> Reachable);
