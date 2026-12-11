using Content.Server._KS14.NPC.Recovery;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Robust.Shared.Timing;

namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     The lone survivor: an NPC with <see cref="KsNpcSurviveSettings.AloneRange"/> that saw a friendly NPC with
///         <see cref="KsNpcFairnessComponent"/> go down within that range, and was then left with no living one within it
///         (<see cref="KsNpcFairnessComponent.LoneSurvivorSince"/>, set when the ally goes down). An NPC that was always on its
///         own is no survivor and fights as any other. While it is alone in its fight (<see cref="IsAloneInFight"/>: a
///         survivor, and still nobody near, or a solo NPC), it never pushes, and does not close in while a lone retreat is armed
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
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private NpcFactionSystem _npcFactionSystem = default!;
    [Dependency] private NpcRecoverySystem _npcRecoverySystem = default!;
    [Dependency] private KsNpcSurviveSystem _ksNpcSurviveSystem = default!;

    [Dependency] private EntityQuery<KsNpcFairnessComponent> _fairnessQuery = default!;
    [Dependency] private EntityQuery<NpcFactionMemberComponent> _factionMemberQuery = default!;

    private readonly HashSet<Entity<KsNpcFairnessComponent>> _nearbyAllies = new();

    /// <summary>
    ///     A friendly NPC going down makes a survivor of each NPC with the settings that had it within
    ///         <see cref="KsNpcSurviveSettings.AloneRange"/> and now has no living ally within it. One that still has company
    ///         is no survivor, and forgets having been one. Deaths are rare, so this walks every fairness NPC once.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnKsNpcFairnessDowned(ref KsNpcFairnessDownedEvent args)
    {
        var downedUid = args.DownedUid;
        if (_fairnessQuery.TryComp(downedUid, out var downedFairnessComponent))
            downedFairnessComponent.LoneSurvivorSince = null;

        var downedMapCoordinates = _transformSystem.GetMapCoordinates(downedUid);
        var downedEntity = (downedUid, _factionMemberQuery.CompOrNull(downedUid));
        var now = _gameTiming.CurTime;

        var query = EntityQueryEnumerator<KsNpcFairnessComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var fairnessComponent, out var transformComponent))
        {
            if (uid == downedUid ||
                fairnessComponent.Survive?.AloneRange is not { } aloneRange ||
                transformComponent.MapID != downedMapCoordinates.MapId ||
                (_transformSystem.GetWorldPosition(transformComponent) - downedMapCoordinates.Position).Length() > aloneRange ||
                !_mobStateSystem.IsAlive(uid) ||
                !_npcFactionSystem.IsEntityFriendly((uid, _factionMemberQuery.CompOrNull(uid)), downedEntity))
            {
                continue;
            }

            fairnessComponent.LoneSurvivorSince = HasCompanyNear(uid, aloneRange) ? null : now;
        }
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> is alone in its fight, so that it never pushes: a lone survivor
    ///         (<see cref="IsAloneSurvivor"/>) or an NPC that is always on its own (<see cref="IsSolo"/>). Two sources, one
    ///         posture. False for an NPC with neither kind of settings. Pure: a lookup.
    /// </summary>
    public bool IsAloneInFight(EntityUid uid)
    {
        return IsAloneSurvivor(uid) || IsSolo(uid);
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> has <see cref="KsNpcFairnessComponent.Solo"/> settings and no living friendly NPC with
    ///         <see cref="KsNpcFairnessComponent"/> within <see cref="KsNpcSoloSettings.CompanyRange"/>. Pure: a lookup.
    /// </summary>
    public bool IsSolo(EntityUid uid)
    {
        return _fairnessQuery.TryComp(uid, out var fairnessComponent) &&
               fairnessComponent.Solo is { } settings &&
               !HasCompanyNear(uid, settings.CompanyRange);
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
            fairnessComponent.Survive is not { AloneRange: { } aloneRange } settings ||
            fairnessComponent.LoneSurvivorSince is not { } survivorSince ||
            settings.LoneMemory is { } loneMemory && _gameTiming.CurTime >= survivorSince + loneMemory)
        {
            return false;
        }

        return !HasCompanyNear(uid, aloneRange);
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

    /// <summary>
    ///     Whether a living friendly NPC with <see cref="KsNpcFairnessComponent"/> other than <paramref name="uid"/> is within
    ///         <paramref name="range"/> of it.
    /// </summary>
    private bool HasCompanyNear(EntityUid uid, float range)
    {
        _nearbyAllies.Clear();
        _entityLookupSystem.GetEntitiesInRange(Transform(uid).Coordinates, range, _nearbyAllies);

        var ownerEntity = (uid, _factionMemberQuery.CompOrNull(uid));
        var found = false;
        foreach (var other in _nearbyAllies)
        {
            if (other.Owner != uid &&
                _mobStateSystem.IsAlive(other.Owner) &&
                _npcFactionSystem.IsEntityFriendly(ownerEntity, (other.Owner, _factionMemberQuery.CompOrNull(other.Owner))))
            {
                found = true;
                break;
            }
        }

        _nearbyAllies.Clear();
        return found;
    }
}
