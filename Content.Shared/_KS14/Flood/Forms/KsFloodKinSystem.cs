using Content.Shared.Interaction.Events;

namespace Content.Shared._KS14.Flood.Forms;

/// <summary>
/// Keeps the Flood from hurting its own in melee.
/// </summary>
public sealed partial class KsFloodKinSystem : EntitySystem
{
    [Dependency] private EntityQuery<KsFloodKinComponent> _kinQuery = default!;

    /// <summary>
    /// Whether both are Flood creatures.
    /// </summary>
    public bool AreKin(EntityUid firstUid, EntityUid secondUid)
        => _kinQuery.HasComp(firstUid) && _kinQuery.HasComp(secondUid);

    // Refuses light attacks and shoves. A wide swing instead leaves kin out of what it hits.
    [SubscribeLocalEvent]
    private void OnGettingAttackedAttempt(Entity<KsFloodKinComponent> entity, ref GettingAttackedAttemptEvent args)
    {
        if (AreKin(args.Attacker, entity.Owner))
            args.Cancelled = true;
    }
}
