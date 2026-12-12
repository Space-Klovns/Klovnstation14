namespace Content.Shared._KS14.Extraction.Exits;

/// <summary>
///     A heavy manifest crate: the cargo a crate pad wants in its cradle before it sends anyone out. Only what lay in the
///         facility when the raid opened counts, by its loot stamp, so a crate brought in does not.
/// </summary>
[RegisterComponent]
public sealed partial class KsRaidManifestCrateComponent : Component;
