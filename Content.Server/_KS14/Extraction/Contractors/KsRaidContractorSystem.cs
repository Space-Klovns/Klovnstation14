using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Robust.Shared.Player;

namespace Content.Server._KS14.Extraction.Contractors;

/// <summary>
///     The one rule for whether a member of a raid's contractor set counts as someone in the raid: the response's
///         triggers and the reinforcements' sight and clearance both ask it. The sets themselves stay as filled by
///         <see cref="Events.KsRaidDeployedEvent"/> and emptied by extraction, so an admin ghost that used the pad,
///         or a body its player left, stays in a set and is only not counted.
/// </summary>
public sealed partial class KsRaidContractorSystem : EntitySystem
{
    [Dependency] private EntityQuery<MobStateComponent> _mobStateQuery = default!;
    [Dependency] private EntityQuery<ActorComponent> _actorQuery = default!;

    /// <summary>
    ///     Whether <paramref name="contractorUid"/> is on <paramref name="raidMapUid"/>, a mob that is alive or
    ///         critical (a downed contractor is still someone to be seen; a ghost has no mob state and is neither),
    ///         and has a player attached (a body its player left is only a body).
    /// </summary>
    public bool IsPresent(EntityUid contractorUid, EntityUid raidMapUid)
    {
        return !TerminatingOrDeleted(contractorUid)
               && Transform(contractorUid).MapUid == raidMapUid
               && _mobStateQuery.TryComp(contractorUid, out var mobStateComponent)
               && mobStateComponent.CurrentState is MobState.Alive or MobState.Critical
               && _actorQuery.HasComp(contractorUid);
    }
}
