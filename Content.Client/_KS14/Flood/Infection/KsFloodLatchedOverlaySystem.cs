using Content.Client._KS14.Graphics;
using Content.Shared._KS14.Flood.Infection;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Flood.Infection;

/// <summary>
/// What a latched player sees for as long as the infector is on them.
/// </summary>
public sealed partial class KsFloodLatchedOverlaySystem : EntitySystem
{
    private static readonly TimeSpan BiteFlashTime = TimeSpan.FromSeconds(0.7);

    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private EntityQuery<KsFloodHostComponent> _hostQuery = default!;

    private TimeSpan _biteEnd;

    /// <summary>Every bite this client was told that it felt.</summary>
    [ViewVariables]
    public int BitesFelt { get; private set; }

    public override void Initialize()
    {
        base.Initialize();
        _overlayManager.AddOverlay(new KsFloodLatchedOverlay());
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlayManager.KsRemoveAndDisposeOverlay<KsFloodLatchedOverlay>();
    }

    /// <summary>
    /// Whether the player has an infector on them.
    /// </summary>
    /// <param name="bite">How strongly the latest bite is still felt, from 1 down to 0.</param>
    public bool TryGetVision(out float bite)
    {
        bite = 0f;
        if (!_hostQuery.TryComp(_playerManager.LocalEntity, out var hostComponent) ||
            hostComponent.LifeStage > ComponentLifeStage.Running)
            return false;

        bite = Math.Clamp((float)((_biteEnd - _gameTiming.RealTime) / BiteFlashTime), 0f, 1f);
        return true;
    }

    [SubscribeNetworkEvent]
    private void OnBiteFelt(KsFloodBiteFeltEvent args)
    {
        BitesFelt++;
        _biteEnd = _gameTiming.RealTime + BiteFlashTime;
    }
}
