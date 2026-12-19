using Content.Server._KS14.Extraction.Events;
using Content.Shared.Rejuvenate;

namespace Content.Server._KS14.Extraction.Hub;

/// <summary>
///     A contractor who extracts successfully is fully healed on arriving back in the hub. Only the extraction event:
///         a death or an admin's return does not raise it.
/// </summary>
public sealed partial class KsExtractionRejuvenateSystem : EntitySystem
{
    [SubscribeLocalEvent]
    private void OnExtracted(ref KsRaidExtractedEvent args)
    {
        if (!TerminatingOrDeleted(args.MobUid))
            RaiseLocalEvent(args.MobUid, new RejuvenateEvent());
    }
}
