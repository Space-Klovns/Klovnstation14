using Content.Shared._KS14.Extraction.Scoring;

namespace Content.Client._KS14.Extraction.Scoring;

/// <summary>
///     Broadcast on the client after an item's loot stamp arrives from the server, for anything that shows it. Subscribe
///         to this, not to the component's <c>AfterAutoHandleStateEvent</c>: only one system may hold that pair,
///         <see cref="KsRaidLootSystem"/>.
/// </summary>
[ByRefEvent]
public readonly record struct KsRaidLootStateChangedEvent(Entity<KsRaidLootComponent> Loot);
