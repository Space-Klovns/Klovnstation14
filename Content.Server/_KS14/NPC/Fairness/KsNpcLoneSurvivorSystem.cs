using Content.Server._KS14.NPC.Recovery;
using Robust.Shared.Timing;

namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     The lone survivor: an NPC with <see cref="KsNpcSurviveSettings.AloneRange"/> that saw a friendly NPC with
///         <see cref="KsNpcFairnessComponent"/> go down within that range, and was then left with no living one within it
///         (<see cref="KsNpcFairnessComponent.LoneSurvivorSince"/>, set when the ally goes down). An NPC that was always on its
///         own is no survivor and fights as any other. While it is alone in its fight (<see cref="IsAloneInFight"/>: a
///         survivor, and still nobody near, or a solo NPC, <see cref="KsNpcSoloSystem.IsSolo"/>), it never pushes, and does
///         not close in while a lone retreat is armed
///         (<see cref="IsLoneCloseInBarred"/>). Once nothing is in sight it gets to cover and holds a corner
///         (<c>LoneRetreatDuePrecondition</c>, then <c>StartLoneHoldOperator</c>) for a time drawn between
///         <see cref="KsNpcSurviveSettings.LoneMinHoldTime"/> and <see cref="KsNpcSurviveSettings.LoneMaxHoldTime"/>: the hold
///         is <see cref="NpcRecoverySystem"/>'s, as for breaking off hurt, so whatever keeps a recovering NPC in place keeps
///         this one there. For <see cref="KsNpcSurviveSettings.LoneRearmTime"/> after the hold it may move to get a shot or
///         search again, and then a lone retreat is armed once more. It stops being a survivor when company is near at an
///         ally's going down, or after <see cref="KsNpcSurviveSettings.LoneMemory"/>.
/// </summary>
public sealed partial class KsNpcLoneSurvivorSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private NpcRecoverySystem _npcRecoverySystem = default!;
    [Dependency] private KsNpcSurviveSystem _ksNpcSurviveSystem = default!;
    [Dependency] private KsNpcSoloSystem _ksNpcSoloSystem = default!;
    [Dependency] private KsNpcCompanySystem _ksNpcCompanySystem = default!;

    [Dependency] private EntityQuery<KsNpcFairnessComponent> _fairnessQuery = default!;

    private readonly List<Entity<KsNpcFairnessComponent, TransformComponent>> _witnesses = new();

    /// <summary>
    ///     A friendly NPC going down makes a survivor of each NPC with the settings that had it within
    ///         <see cref="KsNpcSurviveSettings.AloneRange"/> and now has no living ally within it. One that still has company
    ///         is no survivor, and forgets having been one. After <see cref="KsNpcCompanySystem"/>, which makes every company
    ///         answer due again, so the one that went down no longer counts.
    /// </summary>
    [SubscribeLocalEvent(after: [typeof(KsNpcCompanySystem)])]
    private void OnKsNpcFairnessDowned(ref KsNpcFairnessDownedEvent args)
    {
        var downedUid = args.DownedUid;
        if (_fairnessQuery.TryComp(downedUid, out var downedFairnessComponent))
            downedFairnessComponent.LoneSurvivorSince = null;

        var now = _gameTiming.CurTime;
        _ksNpcCompanySystem.GetFriendlyWitnesses(downedUid, static fairnessComponent => fairnessComponent.Survive?.AloneRange, _witnesses);
        foreach (var (uid, fairnessComponent, _) in _witnesses)
        {
            fairnessComponent.LoneSurvivorSince = _ksNpcCompanySystem.HasCompanyAlone(uid) ? null : now;
        }

        _witnesses.Clear();
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> is alone in its fight, so that it never pushes: a lone survivor
    ///         (<see cref="IsAloneSurvivor"/>) or an NPC that is always on its own (<see cref="KsNpcSoloSystem.IsSolo"/>). Two
    ///         sources, one posture. False for an NPC with neither kind of settings. Pure: a lookup.
    /// </summary>
    public bool IsAloneInFight(EntityUid uid)
    {
        return IsAloneSurvivor(uid) || _ksNpcSoloSystem.IsSolo(uid);
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> is a lone survivor (<see cref="KsNpcFairnessComponent.LoneSurvivorSince"/>, within
    ///         <see cref="KsNpcSurviveSettings.LoneMemory"/>) with still no living friendly NPC with
    ///         <see cref="KsNpcFairnessComponent"/> within <see cref="KsNpcSurviveSettings.AloneRange"/>. False for an NPC
    ///         without the settings, and for one that was always on its own. Pure: a lookup.
    /// </summary>
    public bool IsAloneSurvivor(EntityUid uid)
    {
        if (!_fairnessQuery.TryComp(uid, out var fairnessComponent) ||
            fairnessComponent.Survive is not { AloneRange: not null } settings ||
            fairnessComponent.LoneSurvivorSince is not { } survivorSince ||
            settings.LoneMemory is { } loneMemory && _gameTiming.CurTime >= survivorSince + loneMemory)
        {
            return false;
        }

        return !_ksNpcCompanySystem.HasCompanyAlone(uid);
    }

    /// <summary>
    ///     Whether <paramref name="uid"/>, alone in its fight, must not move closer to a hostile for a shot or a search: true
    ///         while a lone retreat is armed (before its first lone hold, and from its re-arm on). Between the end of a lone
    ///         hold and the re-arm it may, so that a survivor never stands for good with no shot. Pure.
    /// </summary>
    public bool IsLoneCloseInBarred(EntityUid uid)
    {
        return _fairnessQuery.TryComp(uid, out var fairnessComponent) &&
               _gameTiming.CurTime >= fairnessComponent.LoneRetreatReadyAt &&
               IsAloneSurvivor(uid);
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> should get to cover and hold a corner, alone: it is alone, not already holding or
    ///         waiting for meds, and its last lone hold was long enough ago. Pure.
    /// </summary>
    public bool IsLoneRetreatDue(EntityUid uid)
    {
        if (!_fairnessQuery.TryComp(uid, out var fairnessComponent) ||
            _gameTiming.CurTime < fairnessComponent.LoneRetreatReadyAt ||
            _npcRecoverySystem.IsRecovering(uid))
        {
            return false;
        }

        return IsAloneSurvivor(uid);
    }

    /// <summary>
    ///     Starts <paramref name="uid"/>'s lone hold where it stands, if a lone retreat is still due, and sets when it may retreat
    ///         alone again.
    /// </summary>
    public void StartLoneHold(EntityUid uid)
    {
        if (!IsLoneRetreatDue(uid) ||
            !_fairnessQuery.TryComp(uid, out var fairnessComponent) ||
            fairnessComponent.Survive is not { } settings)
        {
            return;
        }

        var holdTime = _ksNpcSurviveSystem.StartHold(uid, settings.LoneMinHoldTime, settings.LoneMaxHoldTime);
        fairnessComponent.LoneRetreatReadyAt = _gameTiming.CurTime + holdTime + settings.LoneRearmTime;
    }
}
