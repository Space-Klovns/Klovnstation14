using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.NPC.Systems;

namespace Content.Server._KS14.Extraction.Response;

public sealed partial class KsRaidResponseSystem
{
    /// <summary>
    ///     Sends the squads on their way to the centre the way a Field Commander orders a unit: as a disturbance there,
    ///         given again every <see cref="KsRaidResponseComponent.ReorderInterval"/>, so they hunt their way in,
    ///         fighting what they meet. A squad that gets there, or is out of time, holds where it is.
    /// </summary>
    private void UpdateSquads(Entity<KsRaidResponseStateComponent, KsRaidMapComponent> raid, KsRaidResponseComponent responseComponent)
    {
        var stateComponent = raid.Comp1;
        if (!_gridQuery.TryComp(raid.Comp2.GridUid, out var gridComponent))
            return;

        var now = _gameTiming.CurTime;
        var centreCoordinates = _mapSystem.GridTileToLocal(raid.Comp2.GridUid, gridComponent, stateComponent.Centre);
        var centrePosition = _transformSystem.ToMapCoordinates(centreCoordinates).Position;
        var arriveRadiusSquared = responseComponent.ArriveRadius * responseComponent.ArriveRadius;
        var outOfTime = now >= stateComponent.DeployedAt + responseComponent.MaxTravelTime;
        var order = now >= stateComponent.NextOrder;
        var underway = false;

        foreach (var squad in stateComponent.Squads)
        {
            if (squad.Arrived)
                continue;

            squad.Members.RemoveAll(memberUid => TerminatingOrDeleted(memberUid) || _mobStateSystem.IsDead(memberUid));
            if (squad.Members.Count == 0)
            {
                squad.Arrived = true;
                continue;
            }

            var there = squad.Members.Exists(memberUid =>
                Transform(memberUid).MapUid == raid.Owner
                && (_transformSystem.GetWorldPosition(memberUid) - centrePosition).LengthSquared() <= arriveRadiusSquared);

            if (there || outOfTime)
            {
                Settle(squad, responseComponent);
                if (there)
                {
                    var arrivedEv = new KsRaidResponseArrivedEvent(stateComponent.RuleUid, raid.Owner, squad.Members);
                    RaiseLocalEvent(ref arrivedEv);
                }

                continue;
            }

            underway = true;
            if (!order)
                continue;

            foreach (var memberUid in squad.Members)
            {
                if (_sensorsQuery.TryComp(memberUid, out var sensorsComponent))
                    _npcSensorSystem.AddEffect((memberUid, sensorsComponent), NpcSensorSystem.DisturbanceCoordinatesSensorKey, centreCoordinates);
            }
        }

        if (order)
            stateComponent.NextOrder = now + responseComponent.ReorderInterval;

        if (!underway)
            stateComponent.Phase = KsRaidResponsePhase.Holding;
    }

    /// <summary>
    ///     The squad holds where it is from now on: no more orders, and the garrison's hearing and home, if the rule
    ///         gives them.
    /// </summary>
    private void Settle(KsRaidResponseSquad squad, KsRaidResponseComponent responseComponent)
    {
        squad.Arrived = true;
        if (responseComponent.ArrivalComponents is not { } arrivalComponents)
            return;

        foreach (var memberUid in squad.Members)
        {
            EntityManager.AddComponents(memberUid, arrivalComponents, removeExisting: true);
        }
    }
}
