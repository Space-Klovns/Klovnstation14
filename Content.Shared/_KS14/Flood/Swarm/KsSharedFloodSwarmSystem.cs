using Content.Shared._KS14.Examine;
using Content.Shared.Examine;

namespace Content.Shared._KS14.Flood.Swarm;

/// <summary>
/// Says how many infectors a swarm consists of. Merging and losing members is the server's business.
/// </summary>
public abstract partial class KsSharedFloodSwarmSystem : EntitySystem
{
    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsFloodSwarmComponent> entity, ref ExaminedEvent args)
    {
        if (entity.Comp.Members <= 1)
            return;

        // One above State, so that the count comes before what the infector is doing.
        using (args.PushKsGroup(nameof(KsFloodSwarmComponent), KsExaminePriority.State + 1))
            args.PushMarkup(Loc.GetString("ks-flood-swarm-count", ("count", entity.Comp.Members)));
    }
}
