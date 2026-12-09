using Robust.Shared.Configuration;

namespace Content.Client.Administration;

internal sealed partial class AdminNameOverlay
{
    /// <summary>
    ///     Undoes each cvar subscription made through <see cref="KsSubscribeCVar{T}"/>.
    /// </summary>
    /// <remarks>
    ///     The configuration manager lives as long as the process; the overlay, as long as the <c>AdminSystem</c> that
    ///     made it. A subscription left behind keeps the overlay, its system and that connection's whole entity world
    ///     alive after every reconnect.
    /// </remarks>
    private readonly List<Action> _ksCVarUnsubscriptions = new();

    private void KsSubscribeCVar<T>(IConfigurationManager config, CVarDef<T> cvar, Action<T> onValueChanged, bool invokeImmediately)
        where T : notnull
    {
        config.OnValueChanged(cvar, onValueChanged, invokeImmediately: invokeImmediately);
        _ksCVarUnsubscriptions.Add(() => config.UnsubValueChanged(cvar, onValueChanged));
    }

    /// <summary>
    ///     Unsubscribes from every cvar this overlay follows. Call when the system that made it shuts down.
    /// </summary>
    public void KsUnsubscribeCVars()
    {
        foreach (var unsubscribe in _ksCVarUnsubscriptions)
            unsubscribe();

        _ksCVarUnsubscriptions.Clear();
    }
}
