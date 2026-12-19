namespace Content.Client._KS14.ZLevel.Mapping;

/// <summary>
///     One row of the z-level mapping window: a map the mapper can go to.
/// </summary>
/// <param name="InStack">Whether the map is in a stack of more than one. A lone map has nothing to move past or leave.</param>
/// <param name="IsZLevel">Whether the map is a z-level at all. One that is not can only be built on.</param>
/// <param name="HasBackdrop">Whether the map draws a space backdrop behind it, which only the bottom of a stack does.</param>
public readonly record struct KsZLevelMappingLevel(
    NetEntity Map,
    int MapId,
    string Name,
    float Depth,
    bool Current,
    bool InStack,
    bool IsZLevel,
    bool HasBackdrop = false);
