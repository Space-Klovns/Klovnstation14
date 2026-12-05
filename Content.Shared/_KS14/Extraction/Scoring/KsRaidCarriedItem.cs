namespace Content.Shared._KS14.Extraction.Scoring;

/// <summary>
///     One item a mob carries, as <see cref="SharedKsRaidLootSystem.CollectCarried"/> lists it.
/// </summary>
/// <param name="Uid">The item.</param>
/// <param name="ParentUid">The item whose container holds it; null for a held or worn item.</param>
/// <param name="SlotId">The inventory slot of a worn item, or the container id inside <paramref name="ParentUid"/>; null in a hand.</param>
/// <param name="InHand">Whether it is held in a hand (the root of its tree).</param>
/// <param name="Depth">0 for a held or worn item, one more for each container it is inside.</param>
public readonly record struct KsRaidCarriedItem(EntityUid Uid, EntityUid? ParentUid, string? SlotId, bool InHand, int Depth);
