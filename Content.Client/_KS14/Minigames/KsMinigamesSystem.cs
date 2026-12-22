using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Minigames;
using Robust.Shared.Configuration;

namespace Content.Client._KS14.Minigames;

/// <summary>The ghost HUD's way to the minigames window: asks the server to open it and follows the replicated switch.</summary>
public sealed partial class KsMinigamesSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _configurationManager = default!;

    /// <summary>Whether the server allows minigames, so the HUD button shows only when it does.</summary>
    public bool Enabled { get; private set; }

    public event Action<bool>? EnabledChanged;

    public override void Initialize()
    {
        base.Initialize();
        Subs.CVar(_configurationManager, KsCCVars.MinigamesEnabled, OnEnabledChanged, invokeImmediately: true);
    }

    /// <summary>Asks the server to open the window. The server checks that the player may use it.</summary>
    public void RequestOpen()
    {
        RaiseNetworkEvent(new KsMinigamesOpenRequestEvent());
    }

    private void OnEnabledChanged(bool enabled)
    {
        Enabled = enabled;
        EnabledChanged?.Invoke(enabled);
    }
}
