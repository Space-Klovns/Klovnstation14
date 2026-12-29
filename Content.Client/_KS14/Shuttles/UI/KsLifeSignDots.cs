using System.Numerics;
using Content.Shared._KS14.Sensors;
using Robust.Client.Graphics;

namespace Content.Client._KS14.Shuttles.UI;

/// <summary>
///     Draws the radar's life signs: one dot per live creature. Aboard dots ride their contact's
///         dead-reckoned hull, floaters sit at their swept world position. Off-view signs are
///         culled outright - they are detail, not contacts, so nothing pins to the rim.
/// </summary>
public sealed class KsLifeSignDots
{
    private const float DotRadius = 1.5f;
    private const int DotSegments = 64;

    /// <summary>Unit ring matching the engine DrawCircle tessellation exactly (64 segments, closed, fan pivots on a RIM vertex), so batched dots stay pixel-identical.</summary>
    private static readonly Vector2[] DotRing = BuildDotRing();

    /// <summary>
    ///     10 whole dots (63 real triangles each) per draw call: the engine stackallocs
    ///         per span vertex and its batch buffer caps near 64k, so one unbounded
    ///         span could blow the render thread over a crowded station.
    /// </summary>
    private const int ChunkVerts = (DotSegments - 1) * 3 * 10;

    /// <summary>Per-frame scratch for the batched dot triangles, one chunk's worth.</summary>
    private readonly Vector2[] _verts = new Vector2[ChunkVerts];

    /// <summary>Draw scratch: this push's contacts by grid, for anchoring aboard dots.</summary>
    private readonly Dictionary<NetEntity, KsSensorContactState> _contactsByGrid = new();

    private static Vector2[] BuildDotRing()
    {
        var ring = new Vector2[DotSegments + 1];
        for (var i = 0; i <= DotSegments; i++)
        {
            var angle = i / (float) DotSegments * MathF.Tau;
            ring[i] = new Vector2(MathF.Sin(angle), MathF.Cos(angle));
        }

        return ring;
    }

    public void Draw(DrawingHandleScreen handle, in KsScopeFrame frame, List<KsLifeSignState>? lifeSigns, List<KsSensorContactState>? contacts)
    {
        if (lifeSigns == null || lifeSigns.Count == 0)
            return;

        IndexContacts(contacts);

        var count = 0;
        foreach (var sign in lifeSigns)
        {
            if (!TryGetWorldPosition(sign, frame.CurTime, out var worldPosition))
                continue;

            var pos = frame.ToView(worldPosition);
            if (frame.ClampToRim(pos, out _))
                continue;

            AddDot(pos, ref count);

            // Chunk is a whole number of dots, so a full buffer lands exactly here.
            if (count == ChunkVerts)
            {
                handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _verts, frame.Hud.LifeSign);
                count = 0;
            }
        }

        if (count > 0)
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _verts.AsSpan(0, count), frame.Hud.LifeSign);
    }

    private void IndexContacts(List<KsSensorContactState>? contacts)
    {
        _contactsByGrid.Clear();
        if (contacts == null)
            return;

        foreach (var contact in contacts)
            _contactsByGrid[contact.Grid] = contact;
    }

    /// <summary>False for a sign aboard a hull there is no contact for.</summary>
    private bool TryGetWorldPosition(KsLifeSignState sign, TimeSpan curTime, out Vector2 worldPosition)
    {
        worldPosition = sign.Position;
        if (sign.Grid is not { } gridNetEntity)
            return true;

        if (!_contactsByGrid.TryGetValue(gridNetEntity, out var contact))
            return false;

        worldPosition = contact.EstimatedPosition(curTime) + contact.Rotation.RotateVec(sign.Position);
        return true;
    }

    private void AddDot(Vector2 pos, ref int count)
    {
        var pivot = pos + DotRing[0] * DotRadius;
        for (var i = 1; i < DotRing.Length - 1; i++)
        {
            _verts[count++] = pivot;
            _verts[count++] = pos + DotRing[i] * DotRadius;
            _verts[count++] = pos + DotRing[i + 1] * DotRadius;
        }
    }
}
