using Content.Shared.Rejuvenate;

namespace Content.Shared.Body;

// Relays the body owns, for events upstream doesn't relay to organs. One subscription per component and event pair:
// another system that needs one of these on a body subscribes to the relayed form on its organ.
public sealed partial class BodySystem
{
    // Organs empty their solutions on it (MetabolizerSystem.Klovn.Rejuvenate.cs).
    [SubscribeLocalEvent]
    private void OnKsRejuvenate(Entity<BodyComponent> entity, ref RejuvenateEvent args)
    {
        RelayEvent(entity, args);
    }
}
