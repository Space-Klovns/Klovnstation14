using System.Numerics;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.CrewVehicle.Interior;
using Content.Shared._KS14.Voice;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server._KS14.Voice;

/// <summary>
///     Who hears a talker, and from where.
/// </summary>
public sealed partial class KsVoiceSystem
{
    private readonly List<INetChannel> _recipientChannels = [];

    /// <summary>
    ///     Listeners on the other side of a crew vehicle's hull from the talker, with where the talker is heard from.
    /// </summary>
    private readonly List<(INetChannel Channel, Vector2 Position, float Range)> _hullRecipients = [];

    /// <summary>
    ///     Fills <see cref="_recipientChannels"/> and <see cref="_hullRecipients"/> with everyone who hears the talker.
    /// </summary>
    private void GatherRecipients(ICommonSession speakerSession, EntityUid speakerUid)
    {
        var speakerCoordinates = _transformSystem.GetMapCoordinates(speakerUid);
        var speakerVisibilityMask = EntityManager.MetaQuery.Comp(speakerUid).VisibilityMask;

        _recipientChannels.Clear();
        _hullRecipients.Clear();
        foreach (var listenerSession in _playerManager.Sessions)
        {
            if (listenerSession == speakerSession ||
                listenerSession.Status != SessionStatus.InGame ||
                listenerSession.AttachedEntity is not { Valid: true } listenerUid ||
                !CanHear(listenerUid) ||
                !CanSee(listenerUid, speakerVisibilityMask))
            {
                continue;
            }

            // From where their eye is: that is the point the client plays everything against, and the map it is on.
            var earUid = GetEarEntity(listenerUid);
            var listenerCoordinates = _transformSystem.GetMapCoordinates(earUid);
            if (listenerCoordinates.MapId == speakerCoordinates.MapId)
            {
                if ((listenerCoordinates.Position - speakerCoordinates.Position).Length() <= _range)
                    _recipientChannels.Add(listenerSession.Channel);

                continue;
            }

            // Another map: only through a crew vehicle's hull is that still near.
            if (TryGetHeardThroughHull(speakerUid, speakerCoordinates, earUid, listenerCoordinates, out var heardPosition, out var heardRange))
                _hullRecipients.Add((listenerSession.Channel, heardPosition, heardRange));
        }
    }

    /// <summary>
    ///     The entity a listener hears from: whatever their eye is targeted at, otherwise themself. The client plays
    ///         voice against its eye, and a crew vehicle's view seat targets the occupant's eye at the hull on the world
    ///         outside while their body sits on the interior's map.
    /// </summary>
    private EntityUid GetEarEntity(EntityUid listenerUid)
    {
        if (_eyeQuery.TryComp(listenerUid, out var eyeComponent) &&
            eyeComponent.Target is { } targetUid &&
            targetUid.IsValid() &&
            !TerminatingOrDeleted(targetUid))
        {
            return targetUid;
        }

        return listenerUid;
    }

    /// <summary>
    ///     Whether the listener hears the talker through a crew vehicle's hull, and from where on the map their eye is on.
    ///         Voice carries through the hull as speech does (<c>KsCrewVehicleChatRelaySystem</c>): distance is
    ///         measured in the world outside, where whoever is inside sits over it, so someone inside hears what is said
    ///         near the hull and is heard near it, within <see cref="KsCCVars.VoiceRange"/>.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Never both on the same map: that is the ordinary case, where the talker's own entity is where they are heard.
    ///     </para>
    ///     <para>
    ///         A talker inside a vehicle whose intercom is on is heard from the hull, which is where it comes out of, as far
    ///             as the intercom's voice range. <paramref name="heardRange"/> is that range when it is more than
    ///             <see cref="KsCCVars.VoiceRange"/>, which the client would otherwise cap the voice at, and zero
    ///             otherwise.
    ///     </para>
    /// </remarks>
    private bool TryGetHeardThroughHull(
        EntityUid speakerUid,
        MapCoordinates speakerCoordinates,
        EntityUid listenerUid, // the listener's ear entity (GetEarEntity), where their eye is
        MapCoordinates listenerCoordinates,
        out Vector2 heardPosition,
        out float heardRange)
    {
        heardPosition = default;
        heardRange = 0f;

        // Where each side is over the world outside, when it is inside a vehicle.
        MapCoordinates? speakerWorld = null;
        if (_interiorSystem.TryGetVehicle(speakerUid, out var speakerVehicle))
            speakerWorld = _interiorSystem.InteriorToWorld(speakerVehicle.Value, speakerCoordinates.Position);

        Entity<KsCrewVehicleInteriorComponent>? listenerVehicle = null;
        MapCoordinates? listenerWorld = null;
        if (_interiorSystem.TryGetVehicle(listenerUid, out var foundVehicle))
        {
            listenerVehicle = foundVehicle;
            listenerWorld = _interiorSystem.InteriorToWorld(foundVehicle.Value, listenerCoordinates.Position);
        }

        // The talker's place and the listener's on one common map: the outside world when they are in or beside
        //      vehicles; a vehicle sat on another's interior map makes that map the common one instead.
        MapCoordinates talkerCommon;
        MapCoordinates listenerCommon;
        var talkerIsOverTheWorld = true;
        if (speakerWorld is { } outsideTalker && outsideTalker.MapId == listenerCoordinates.MapId)
        {
            talkerCommon = outsideTalker;
            listenerCommon = listenerCoordinates;
        }
        else if (listenerWorld is { } outsideListener && outsideListener.MapId == speakerCoordinates.MapId)
        {
            talkerIsOverTheWorld = false;
            talkerCommon = speakerCoordinates;
            listenerCommon = outsideListener;
        }
        else if (speakerWorld is { } worldTalker && listenerWorld is { } worldListener && worldTalker.MapId == worldListener.MapId)
        {
            talkerCommon = worldTalker;
            listenerCommon = worldListener;
        }
        else
        {
            return false;
        }

        var range = _range;
        if (talkerIsOverTheWorld && _intercomSystem.TryGetEnabledIntercom(speakerUid, out var intercom))
        {
            // Out of the loudspeaker, not from where the talker sits.
            var hullCoordinates = _transformSystem.GetMapCoordinates(intercom.Owner);
            if (hullCoordinates.MapId == talkerCommon.MapId)
            {
                talkerCommon = hullCoordinates;
                range = MathF.Max(range, KsVoiceFrameMessage.SanitizeHullRange(intercom.Comp.VoiceRange));
                heardRange = range > _range ? range : 0f;
            }
        }

        if ((listenerCommon.Position - talkerCommon.Position).Length() > range)
            return false;

        // On the listener's own map: over the interior they are in, or the world they stand in.
        heardPosition = listenerVehicle is { } vehicle && listenerCommon.MapId != listenerCoordinates.MapId
            ? _interiorSystem.WorldToInterior(vehicle, talkerCommon.Position)
            : talkerCommon.Position;
        return true;
    }

    /// <summary>
    ///     Whether the listener could see the speaker at all: the same visibility-layer rule PVS applies, so voice
    ///         never reaches anyone the speaker's entity is never sent to. That keeps ghosts, and anything else on a
    ///         layer living eyes lack, out of living players' voice exactly as they are out of their view.
    /// </summary>
    private bool CanSee(EntityUid listenerUid, int speakerVisibilityMask)
    {
        var listenerMask = EyeComponent.DefaultVisibilityMask;
        if (_eyeQuery.TryComp(listenerUid, out var eyeComponent))
            listenerMask |= eyeComponent.VisibilityMask;

        return (listenerMask & speakerVisibilityMask) == speakerVisibilityMask;
    }

    private bool CanHear(EntityUid listenerUid)
    {
        if (_ghostQuery.HasComp(listenerUid))
            return true;

        return !_mobStateSystem.IsIncapacitated(listenerUid) && !_sleepingQuery.HasComp(listenerUid);
    }
}
