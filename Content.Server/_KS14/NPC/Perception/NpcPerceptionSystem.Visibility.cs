using System.Numerics;
using Content.Shared._KS14.NPC;
using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.Perception;

public sealed partial class NpcPerceptionSystem
{
    /// <summary>
    ///     A target with stealth below this visibility, from -1 to 1, is not seen at all.
    /// </summary>
    private const float StealthVisibilityThreshold = 0.5f;

    /// <summary>
    ///     Whether the NPC can see the target now. Inside any container it cannot, ever. Otherwise it needs line of
    ///         sight, and - with light detection on - the target has to be conspicuous: close, lit, or moving fast.
    /// </summary>
    /// <remarks>
    ///     A target the NPC is already watching (<paramref name="watched"/>) stays seen in the dark for a while,
    ///         and for as long as it keeps moving: the NPC follows a silhouette it already has its eyes on. Without
    ///         that, someone walking through patchy light pops in and out of existence for it. Standing still in the
    ///         dark for <see cref="NpcPerceptionComponent.DarkTrackTime"/> loses it (and, where it is set, so does moving
    ///         in it for <see cref="NpcPerceptionComponent.MaxDarkTrackTime"/>), and spotting a target in the
    ///         dark in the first place needs it to be conspicuous. A cloaked target is not seen at all.
    /// </remarks>
    private bool CanSee(Entity<NpcPerceptionComponent> entity,
        MapCoordinates observerMapCoordinates,
        EntityUid targetUid,
        float range,
        NpcContact? watched,
        TimeSpan now,
        out bool conspicuous,
        out Vector2 targetVelocity,
        out float seenLight)
    {
        conspicuous = false;
        targetVelocity = Vector2.Zero;
        seenLight = float.NaN;

        if (_containerSystem.IsEntityOrParentInContainer(targetUid))
            return false;

        // Cloaked: the same threshold as TargetIsVisibleCon. Only a target that has stealth pays for the check.
        if (_stealthQuery.TryComp(targetUid, out var stealthComponent) &&
            _stealthSystem.GetVisibility(targetUid, stealthComponent) < StealthVisibilityThreshold)
            return false;

        var targetMapCoordinates = _transformSystem.GetMapCoordinates(targetUid);
        if (targetMapCoordinates.MapId != observerMapCoordinates.MapId)
            return false;

        var distanceSquared = (targetMapCoordinates.Position - observerMapCoordinates.Position).LengthSquared();
        if (distanceSquared > range * range ||
            !_npcLineOfSightSystem.InLineOfSight(observerMapCoordinates, targetMapCoordinates, range, entity.Comp.SeesThroughSmoke))
            return false;

        targetVelocity = _physicsSystem.GetMapLinearVelocity(targetUid);
        var speed = targetVelocity.Length();

        // Cheapest first: the light level is the only part that is not a field read. Close enough counts as lit.
        if (distanceSquared <= entity.Comp.ProximityRange * entity.Comp.ProximityRange)
        {
            seenLight = 1f;
            conspicuous = true;
        }
        else
        {
            conspicuous = StandsOutAtRange(entity, targetUid, speed, out seenLight);
        }

        if (conspicuous)
            return true;

        if (watched is not { } watchedContact)
            return false;

        var sinceConspicuous = now - watchedContact.LastConspicuous;
        if (sinceConspicuous <= entity.Comp.DarkTrackTime)
            return true;

        return speed >= entity.Comp.TrackSpeed &&
            (entity.Comp.MaxDarkTrackTime is not { } maxDarkTrackTime || sinceConspicuous <= maxDarkTrackTime);
    }

    /// <summary>
    ///     Whether <paramref name="targetUid"/> stands out to the observer from further off than
    ///         <see cref="NpcPerceptionComponent.ProximityRange"/>: moving fast, or lit enough for its eyes.
    ///         <paramref name="seenLight"/> is how lit it looked, or NaN if moving fast was enough.
    /// </summary>
    private bool StandsOutAtRange(Entity<NpcPerceptionComponent> entity, EntityUid targetUid, float speed, out float seenLight)
    {
        seenLight = float.NaN;
        if (speed >= entity.Comp.RevealSpeed)
            return true;

        seenLight = GetSeenLightLevel(entity.AsNullable(), _npcLightDetectionSystem.GetLightLevel(targetUid));
        return seenLight >= entity.Comp.MinimumLightLevel;
    }

    /// <summary>
    ///     How lit <paramref name="targetUid"/> looks to <paramref name="observer"/>, after its dark vision, from 0 to 1.
    ///         For a target in sight, what perception made of it when it last looked (<see cref="NpcContact.SeenLight"/>),
    ///         rather than a second working out that may disagree; otherwise worked out now. Fully lit within
    ///         <see cref="NpcPerceptionComponent.ProximityRange"/>; the plain light level for an NPC without perception.
    /// </summary>
    public float GetSeenLight(Entity<NpcPerceptionComponent?> observer, EntityUid targetUid)
    {
        if (!_perceptionQuery.Resolve(observer.Owner, ref observer.Comp, false))
            return _npcLightDetectionSystem.GetLightLevel(targetUid);

        if (observer.Comp.Contacts.TryGetValue(targetUid, out var contact) &&
            contact.State == NpcContactState.Visible &&
            !float.IsNaN(contact.SeenLight))
            return contact.SeenLight;

        var lightLevel = _npcLightDetectionSystem.GetPerceivedLightLevel(observer.Owner, targetUid, observer.Comp.ProximityRange);
        return GetSeenLightLevel(observer, lightLevel);
    }

    /// <summary>
    ///     How near <paramref name="observer"/> has to get to notice <paramref name="targetUid"/> as things stand, given a
    ///         clear line to it: as far as it can see if the target stands out (lit, or moving fast), otherwise only within
    ///         <see cref="NpcPerceptionComponent.ProximityRange"/>. A line to a hostile in the dark is not sight of it, and
    ///         one going to back up a squadmate has to get this close to join in. Its whole sight range for an NPC without
    ///         perception, or with light detection off.
    /// </summary>
    public float GetNoticeRange(Entity<NpcPerceptionComponent?> observer, EntityUid targetUid)
    {
        var range = GetVisionRange(observer.Owner);

        if (!_perceptionQuery.Resolve(observer.Owner, ref observer.Comp, false))
            return range;

        var speed = _physicsSystem.GetMapLinearVelocity(targetUid).Length();
        if (speed >= observer.Comp.RevealSpeed || GetSeenLight(observer, targetUid) >= observer.Comp.MinimumLightLevel)
            return range;

        return MathF.Min(range, observer.Comp.ProximityRange);
    }
}
