using System.Numerics;
using Content.Shared._KS14.Planet;
using Content.Shared._KS14.Portal;
using Robust.Server.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Server._KS14.Planet;

/// <summary>
///     The eyes past the edges of a wrapping planet that show players what lies across the seam.
/// </summary>
public sealed partial class KsPlanetSystem
{
    [Dependency] private ViewSubscriberSystem _viewSubscribers = default!;

    /// <summary>
    ///     Each player's eyes past the edges they are near, by the shift from the player to the eye.
    /// </summary>
    private readonly Dictionary<ICommonSession, Dictionary<Vector2, EntityUid>> _mirrorEyes = new();

    private readonly List<Vector2> _shifts = new();
    private readonly List<Vector2> _keptShifts = new();
    private readonly List<Vector2> _unwantedShifts = new();
    private readonly List<ICommonSession> _goneSessions = new();

    /// <summary>
    ///     Gives every player near an edge of a wrapping planet an eye past it, at the same spot across the planet, so
    ///         that PVS sends them what lies across the seam as it sends what lies around them. The eye is also a loader,
    ///         so the far side streams in, if the player is one. Up to three near a corner; none in the middle of a planet.
    /// </summary>
    private void UpdateMirrorEyes()
    {
        foreach (var session in _players.Sessions)
        {
            WrapPlayer(session);
            UpdateMirrorEyes(session);
        }

        // Players who left the server altogether.
        _goneSessions.Clear();

        foreach (var session in _mirrorEyes.Keys)
        {
            if (session.Status == Robust.Shared.Enums.SessionStatus.Disconnected)
                _goneSessions.Add(session);
        }

        foreach (var session in _goneSessions)
        {
            RemoveMirrorEyes(session);
        }
    }

    /// <summary>
    ///     Puts a player past an edge back. A ghost above all: no seam carries it, and as it streams nothing in, the
    ///         planet need not be among the active ones whose strays are looked for.
    /// </summary>
    private void WrapPlayer(ICommonSession session)
    {
        if (session.AttachedEntity is { } attached &&
            EntityManager.TransformQuery.TryComp(attached, out var xform) &&
            _dataQuery.TryComp(xform.MapUid, out var data) &&
            data.Terrain is { Wrap: true } layout)
        {
            WrapStray(xform.MapUid.Value, layout, attached);
        }
    }

    /// <summary>
    ///     Whether something a player sees through streams terrain in: not a plain ghost, nor the eyes across the seam
    ///         that one is given.
    /// </summary>
    private bool MayLoad(EntityUid uid)
    {
        if (_mirrorQuery.TryComp(uid, out var mirrorComponent))
            return mirrorComponent.LoadsTerrain;

        return !_ghostQuery.HasComp(uid) || _tags.HasTag(uid, AllowBiomeLoadingTag);
    }

    /// <summary>
    ///     A player who has just crossed is given the eyes for their new side at once: left to the next update, which
    ///         may come before the crossing in a tick, the side they came from would be out of view for a tick, and
    ///         everything over there, decals included, would be sent again and pop back in late.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnActorTravelled(Entity<ActorComponent> ent, ref KsPortalTravelledEvent args)
    {
        UpdateMirrorEyes(ent.Comp.PlayerSession);
    }

    private void UpdateMirrorEyes(ICommonSession session)
    {
        _shifts.Clear();
        _keptShifts.Clear();

        if (session.AttachedEntity is { } attached &&
            EntityManager.TransformQuery.TryComp(attached, out var xform) &&
            _dataQuery.TryComp(xform.MapUid, out var data) &&
            data.Terrain is { Wrap: true } layout)
        {
            var position = _transform.GetWorldPosition(xform);
            MirrorShifts(layout, position, _loadRange, _shifts);
            MirrorShifts(layout, position, _loadRange + MirrorLinger, _keptShifts);

            if (_keptShifts.Count > 0)
                PlaceMirrorEyes(session, xform.MapUid.Value, position, MayLoad(attached));
        }

        if (_keptShifts.Count == 0 && _mirrorEyes.ContainsKey(session))
            RemoveMirrorEyes(session);
    }

    /// <summary>
    ///     How far past the range eyes are made at an existing one is kept: walking back and forth along that line
    ///         would otherwise drop and remake the eye, and send everything across the seam again each time.
    /// </summary>
    private const int MirrorLinger = KsPlanetTerrain.ChunkSize;

    /// <summary>
    ///     How far across the planet what lies past each edge within <paramref name="range"/> is: the shifts from a
    ///         point past an edge to the same point on the planet.
    /// </summary>
    private static void MirrorShifts(KsPlanetTerrain layout, Vector2 position, float range, List<Vector2> shifts)
    {
        var bounds = layout.Bounds;
        var x = position.X > bounds.Right - range ? -layout.Width : position.X < bounds.Left + range ? layout.Width : 0;
        var y = position.Y > bounds.Top - range ? -layout.Height : position.Y < bounds.Bottom + range ? layout.Height : 0;

        if (x != 0)
            shifts.Add(new Vector2(x, 0));

        if (y != 0)
            shifts.Add(new Vector2(0, y));

        if (x != 0 && y != 0)
            shifts.Add(new Vector2(x, y));
    }

    private void PlaceMirrorEyes(ICommonSession session, EntityUid planet, Vector2 position, bool loadsTerrain)
    {
        if (!_mirrorEyes.TryGetValue(session, out var eyes))
        {
            eyes = new Dictionary<Vector2, EntityUid>();
            _mirrorEyes[session] = eyes;
        }

        // Eyes for edges no longer near, or left on another planet.
        _unwantedShifts.Clear();

        foreach (var (shift, eye) in eyes)
        {
            if (!_keptShifts.Contains(shift) || TerminatingOrDeleted(eye) || Transform(eye).MapUid != planet)
                _unwantedShifts.Add(shift);
        }

        foreach (var shift in _unwantedShifts)
        {
            RemoveMirrorEye(session, eyes, shift);
        }

        foreach (var shift in _keptShifts)
        {
            var target = position + shift;

            if (eyes.TryGetValue(shift, out var eye))
            {
                _transform.SetWorldPosition(eye, target);
                // The same player's eye outlives their dying, or their ghost becoming an admin's.
                _mirrorQuery.Comp(eye).LoadsTerrain = loadsTerrain;
                continue;
            }

            // Only kept, not made, out here.
            if (!_shifts.Contains(shift))
                continue;

            eye = Spawn(null, new EntityCoordinates(planet, target));
            EnsureComp<EyeComponent>(eye);
            EnsureComp<KsPlanetMirrorEyeComponent>(eye).LoadsTerrain = loadsTerrain;
            _viewSubscribers.AddViewSubscriber(eye, session);
            eyes[shift] = eye;
        }
    }

    private void RemoveMirrorEyes(ICommonSession session)
    {
        if (!_mirrorEyes.Remove(session, out var eyes))
            return;

        foreach (var eye in eyes.Values)
        {
            if (TerminatingOrDeleted(eye))
                continue;

            if (session.Status != Robust.Shared.Enums.SessionStatus.Disconnected)
                _viewSubscribers.RemoveViewSubscriber(eye, session);

            QueueDel(eye);
        }
    }

    private void RemoveMirrorEye(ICommonSession session, Dictionary<Vector2, EntityUid> eyes, Vector2 shift)
    {
        if (!eyes.Remove(shift, out var eye) || TerminatingOrDeleted(eye))
            return;

        _viewSubscribers.RemoveViewSubscriber(eye, session);
        QueueDel(eye);
    }
}
