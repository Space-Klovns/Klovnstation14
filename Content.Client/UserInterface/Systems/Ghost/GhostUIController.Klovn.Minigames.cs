using Content.Client._KS14.Minigames;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controllers;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.UserInterface.Systems.Ghost;

public sealed partial class GhostUIController : IOnSystemChanged<KsMinigamesSystem>
{
    [UISystemDependency] private readonly KsMinigamesSystem? _ksMinigamesSystem = default;

    public void OnSystemLoaded(KsMinigamesSystem system)
    {
        system.EnabledChanged += OnKsMinigamesEnabledUpdated;
    }

    public void OnSystemUnloaded(KsMinigamesSystem system)
    {
        system.EnabledChanged -= OnKsMinigamesEnabledUpdated;
    }

    private void OnKsMinigamesEnabledUpdated(bool enabled)
    {
        Gui?.SetMinigamesEnabled(enabled);
    }

    private void OnKsMinigamesPressed(BaseButton.ButtonEventArgs args)
    {
        _ksMinigamesSystem?.RequestOpen();
    }
}
