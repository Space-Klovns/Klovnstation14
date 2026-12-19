using Content.Shared._KS14.Extraction.Scoring;

namespace Content.Client._KS14.Extraction.Scoring;

/// <summary>
///     Reads the loot stamps the server sends, so the client predicts a sale, and re-broadcasts each new stamp as
///         <see cref="KsRaidLootStateChangedEvent"/> for whatever shows it.
/// </summary>
public sealed partial class KsRaidLootSystem : KsSharedRaidLootSystem
{
    [SubscribeLocalEvent]
    private void OnLootAfterState(Entity<KsRaidLootComponent> loot, ref AfterAutoHandleStateEvent args)
    {
        var ev = new KsRaidLootStateChangedEvent(loot);
        RaiseLocalEvent(ref ev);
    }
}
