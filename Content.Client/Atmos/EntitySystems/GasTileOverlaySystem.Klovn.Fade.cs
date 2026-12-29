using Content.Client._KS14.Atmos.GasOverlayFade;
using Content.Shared._KS14.CCVar;
using Content.Shared.Atmos;
using Content.Shared.CCVar;
using Robust.Shared.Timing;

namespace Content.Client.Atmos.EntitySystems;

/// <summary>
///     Updates arrive only a few times a second, so the overlays blend between them. A chunk seen for the first
///         time (such as one entering PVS) has nothing to blend from and shows at once.
/// </summary>
public sealed partial class GasTileOverlaySystem
{
    [Dependency] private IGameTiming _ksGameTiming = default!;

    /// <summary>
    ///     Keyed by the chunk object in <c>GasTileOverlayComponent.Chunks</c>. A fade left behind by a chunk or
    ///         grid that went away just runs out.
    /// </summary>
    private readonly Dictionary<GasOverlayChunk, KsGasChunkFade> _ksFades = new();
    private readonly Stack<KsGasChunkFade> _ksFadePool = new();
    private float _ksFadeDuration;

    private void KsInitializeFades()
    {
        Subs.CVar(ConfMan, CCVars.NetGasOverlayTickRate, value => _ksFadeDuration = value > 1f ? 1f / value : 1f, true);
        Subs.CVar(ConfMan, KsCCVars.AtmosGasHaze, value => _ksGasHaze = value, invokeImmediately: true);
    }

    /// <summary>
    ///     Must be called before <paramref name="next"/> is put into <paramref name="chunks"/>.
    /// </summary>
    public void KsBeginFade(Dictionary<Vector2i, GasOverlayChunk> chunks, GasOverlayChunk next)
    {
        if (!chunks.TryGetValue(next.Index, out var old) || ReferenceEquals(old, next))
            return;

        var running = _ksFades.Remove(old, out var fade);
        if (!running && !_ksFadePool.TryPop(out fade))
            fade = new KsGasChunkFade(VisibleGasId.Length);

        if (!fade!.Begin(old, next, running))
        {
            _ksFadePool.Push(fade);
            return;
        }

        fade.Duration = _ksFadeDuration;
        _ksFades[next] = fade;
    }

    /// <returns>The blend running on this chunk, or null to draw its data as it is.</returns>
    public KsGasChunkFade? KsGetFade(GasOverlayChunk chunk)
    {
        return _ksFades.Count == 0 ? null : _ksFades.GetValueOrDefault(chunk);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        if (_ksFades.Count == 0 || _ksGameTiming.Paused)
            return;

        foreach (var (chunk, fade) in _ksFades)
        {
            fade.Age += frameTime;
            if (fade.Age < fade.Duration)
                continue;

            _ksFades.Remove(chunk);
            _ksFadePool.Push(fade);
        }
    }
}
