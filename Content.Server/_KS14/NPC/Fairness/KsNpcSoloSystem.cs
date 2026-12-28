using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Recovery;
using Content.Shared._KS14.NPC;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     An NPC that is always on its own plays defensive and strategic (<see cref="KsNpcSoloSettings"/>), where one in company
///         pushes. <see cref="IsSolo"/> says whether it is; this decides what it is due to do:
///     <list type="bullet">
///         <item>Take cover with a line of fire to a hostile in sight, rather than walk in (<see cref="KsNpcSoloAction.Cover"/>).</item>
///         <item>Give ground to the next cover when the hostile closes within <see cref="KsNpcSoloSettings.FallBackRange"/>
///             (<see cref="KsNpcSoloAction.FallBack"/>).</item>
///         <item>On losing sight, check the last-seen spot only if it was within <see cref="KsNpcSoloSettings.CheckRange"/> then; if it
///             is farther, set up watching the way in and wait (<see cref="KsNpcSoloAction.Ambush"/>), the hold being
///             <see cref="NpcRecoverySystem"/>'s as for any other hold.</item>
///     </list>
///     HTN asks <see cref="IsSolo"/>, <see cref="IsDue"/> and <see cref="IsLostContactFar"/>, records an attempt when the search's
///         plan starts (<see cref="RecordAttempt"/>: a search that finds no spot is not repeated at once), and starts the watch's hold
///         (<see cref="StartAmbush"/>). Closing in and pushing are barred through <see cref="KsNpcLoneSurvivorSystem"/>.
/// </summary>
public sealed partial class KsNpcSoloSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private Content.Shared._KS14.Planet.KsPlanetWrapSystem _planetWrapSystem = default!;
    [Dependency] private NpcPerceptionSystem _npcPerceptionSystem = default!;
    [Dependency] private NpcRecoverySystem _npcRecoverySystem = default!;
    [Dependency] private KsNpcCompanySystem _ksNpcCompanySystem = default!;
    [Dependency] private KsNpcSurviveSystem _ksNpcSurviveSystem = default!;

    [Dependency] private EntityQuery<KsNpcFairnessComponent> _fairnessQuery = default!;

    private readonly HashSet<EntityUid> _visibleContacts = new();
    private readonly List<NpcContactState> _visibleStates = new() { NpcContactState.Visible };

    /// <summary>
    ///     Whether <paramref name="uid"/> has <see cref="KsNpcFairnessComponent.Solo"/> settings and no living friendly NPC with
    ///         <see cref="KsNpcFairnessComponent"/> within <see cref="KsNpcSoloSettings.CompanyRange"/>
    ///         (<see cref="KsNpcCompanySystem.HasCompanySolo"/>). Pure: a read.
    /// </summary>
    public bool IsSolo(EntityUid uid)
    {
        return _fairnessQuery.TryComp(uid, out var fairnessComponent) &&
               fairnessComponent.Solo != null &&
               !_ksNpcCompanySystem.HasCompanySolo(uid);
    }

    /// <summary>
    ///     Whether <paramref name="uid"/>, solo, is due to do <paramref name="action"/>: it has not done it too recently, is not
    ///         holding or waiting for meds, and for <see cref="KsNpcSoloAction.FallBack"/> a hostile is pressing it, for
    ///         <see cref="KsNpcSoloAction.Ambush"/> the hostile it lost is far. Pure.
    /// </summary>
    public bool IsDue(EntityUid uid, KsNpcSoloAction action)
    {
        if (!_fairnessQuery.TryComp(uid, out var fairnessComponent) ||
            fairnessComponent.Solo is not { } settings ||
            _npcRecoverySystem.IsRecovering(uid) ||
            !IsSolo(uid))
        {
            return false;
        }

        var now = _gameTiming.CurTime;
        return action switch
        {
            KsNpcSoloAction.Cover => now >= fairnessComponent.SoloCoverReadyAt,
            KsNpcSoloAction.FallBack => now >= fairnessComponent.SoloFallBackReadyAt && IsPressed(uid, settings.FallBackRange),
            KsNpcSoloAction.Ambush => now >= fairnessComponent.SoloAmbushReadyAt && IsLostContactFar(uid, settings, far: true),
            _ => false,
        };
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> is solo and has lost sight of a hostile, within
    ///         <see cref="KsNpcSoloSettings.LostMaxAge"/>, that was last seen farther than
    ///         <see cref="KsNpcSoloSettings.CheckRange"/> from where it stood then (<paramref name="far"/>), or no farther (not
    ///         <paramref name="far"/>; <see cref="NpcContact.LostDistance"/>).
    ///         False with no such hostile either way. Pure.
    /// </summary>
    public bool IsLostContactFar(EntityUid uid, bool far)
    {
        return _fairnessQuery.TryComp(uid, out var fairnessComponent) &&
               fairnessComponent.Solo is { } settings &&
               IsSolo(uid) &&
               IsLostContactFar(uid, settings, far);
    }

    /// <summary>
    ///     Records that <paramref name="uid"/> looked for a spot for <paramref name="action"/>, found or not, so that it is not
    ///         due to again before its interval has passed. <see cref="KsNpcSoloAction.Ambush"/> is recorded by
    ///         <see cref="StartAmbush"/>, once the hold starts.
    /// </summary>
    public void RecordAttempt(EntityUid uid, KsNpcSoloAction action)
    {
        if (!_fairnessQuery.TryComp(uid, out var fairnessComponent) ||
            fairnessComponent.Solo is not { } settings)
            return;

        var now = _gameTiming.CurTime;
        switch (action)
        {
            case KsNpcSoloAction.Cover:
                fairnessComponent.SoloCoverReadyAt = now + settings.CoverInterval;
                break;
            case KsNpcSoloAction.FallBack:
                fairnessComponent.SoloFallBackReadyAt = now + settings.FallBackInterval;
                // A new spot is the search for cover too: the next one is not due at once.
                fairnessComponent.SoloCoverReadyAt = now + settings.CoverInterval;
                break;
        }
    }

    /// <summary>
    ///     Starts <paramref name="uid"/>'s watch of the way in where it stands (<see cref="NpcRecoverySystem.StartHold"/>) for a time
    ///         drawn between <see cref="KsNpcSoloSettings.AmbushMinHoldTime"/> and <see cref="KsNpcSoloSettings.AmbushMaxHoldTime"/>,
    ///         and sets when it may set up another.
    /// </summary>
    public void StartAmbush(EntityUid uid)
    {
        // Not IsDue: by the time it is in place the hostile may be too old to count as lost, and the watch goes ahead.
        if (!_fairnessQuery.TryComp(uid, out var fairnessComponent) ||
            fairnessComponent.Solo is not { } settings ||
            _gameTiming.CurTime < fairnessComponent.SoloAmbushReadyAt ||
            _npcRecoverySystem.IsRecovering(uid))
            return;

        var holdTime = _ksNpcSurviveSystem.StartHold(uid, settings.AmbushMinHoldTime, settings.AmbushMaxHoldTime);
        fairnessComponent.SoloAmbushReadyAt = _gameTiming.CurTime + holdTime + settings.AmbushRearmTime;
    }

    /// <summary>
    ///     How far <paramref name="uid"/> looks for cover, a place to fall back to and a place to watch from, with how close a
    ///         hostile must come to press it, if it has solo settings.
    /// </summary>
    public bool TryGetRanges(EntityUid uid, out float coverRange, out float fallBackRange)
    {
        coverRange = 0f;
        fallBackRange = 0f;

        if (!_fairnessQuery.TryComp(uid, out var fairnessComponent) ||
            fairnessComponent.Solo is not { } settings)
            return false;

        coverRange = settings.CoverRange;
        fallBackRange = settings.FallBackRange;
        return true;
    }

    /// <summary>
    ///     <see cref="IsLostContactFar(EntityUid, bool)"/> for an NPC already known to be solo, with its settings.
    /// </summary>
    private bool IsLostContactFar(EntityUid uid, KsNpcSoloSettings settings, bool far)
    {
        if (!_npcPerceptionSystem.TryGetLatestLostContact(uid, settings.LostMaxAge, out _, out var contact))
            return false;

        // Judged from where it stood when it lost sight: walking about afterwards (an idle wander) must not turn a far one,
        //      which it is not to chase, into a near one it goes to look at. Now, for one it never saw itself.
        var distance = float.IsNaN(contact.LostDistance) ? GetDistance(uid, contact.LastKnownCoordinates) : contact.LostDistance;
        return (distance > settings.CheckRange) == far;
    }

    /// <summary>
    ///     Whether a hostile <paramref name="uid"/> sees is within <paramref name="range"/> of it.
    /// </summary>
    private bool IsPressed(EntityUid uid, float range)
    {
        _visibleContacts.Clear();
        _npcPerceptionSystem.GetContacts(uid, _visibleStates, false, _visibleContacts);

        var pressed = false;
        foreach (var contactUid in _visibleContacts)
        {
            if (GetDistance(uid, new EntityCoordinates(contactUid, default)) > range)
                continue;

            pressed = true;
            break;
        }

        _visibleContacts.Clear();
        return pressed;
    }

    /// <summary>
    ///     How far <paramref name="uid"/> is from <paramref name="coordinates"/>; infinite on another map, or relative to an entity
    ///         that is gone: contacts can name a hostile deleted since perception last updated, and planning reads them meanwhile.
    /// </summary>
    private float GetDistance(EntityUid uid, EntityCoordinates coordinates)
    {
        var ownerCoordinates = _transformSystem.GetMapCoordinates(uid);
        var otherCoordinates = _transformSystem.ToMapCoordinates(coordinates, logError: false);
        return ownerCoordinates.MapId == otherCoordinates.MapId
            ? _planetWrapSystem.Delta(ownerCoordinates, otherCoordinates).Length()
            : float.PositiveInfinity;
    }
}
