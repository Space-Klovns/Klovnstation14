using Content.Server._KS14.Power;
using Content.Server.Power.Components;
using Content.Shared.Database;
using Content.Shared.Power;

namespace Content.Server.Power.EntitySystems;

public sealed partial class CableSystem
{
    /// <summary>Severs a cuttable MV or HV cable, retaining its usual dropped cable and live arc behavior.</summary>
    public bool KsTryMalfunction(EntityUid uid, CableComponent? cable = null)
    {
        if (!Resolve(uid, ref cable, false) || TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid) ||
            !Transform(uid).Anchored || cable.CuttingQuality == null ||
            cable.CableType is not (CableType.MediumVoltage or CableType.HighVoltage))
            return false;

        var transform = Transform(uid);
        var anchorEvent = new CableAnchorStateChangedEvent(transform);
        RaiseLocalEvent(uid, ref anchorEvent);
        var fault = new KsCableMalfunctionEvent();
        RaiseLocalEvent(uid, ref fault);

        // A live arc can itself destroy the cable. Do not duplicate its drop or deletion.
        if (TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid))
            return true;

        _adminLogger.Add(LogType.CableCut, LogImpact.High, $"The {ToPrettyString(uid)} at {transform.Coordinates} failed due to an equipment malfunction.");
        Spawn(cable.CableDroppedOnCutPrototype, transform.Coordinates);
        QueueDel(uid);
        return true;
    }
}
