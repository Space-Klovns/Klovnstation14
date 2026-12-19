using Content.Server.GameTicking;
using Robust.Shared.Console;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Server.Mapping;

// What the commands that start mapping do once their map is there.
public sealed partial class MappingSystem
{
    /// <summary>
    ///     Sets a mapper up to map: as an admin ghost, with nothing that interrupts mapping on, autosaving
    ///         <paramref name="autosaveUid"/> and standing on <paramref name="teleportMapId"/>.
    /// </summary>
    /// <param name="autosaveName">What the autosaved files are called.</param>
    public void StartMapping(
        IConsoleShell shell,
        ICommonSession player,
        EntityUid autosaveUid,
        string autosaveName,
        MapId teleportMapId)
    {
        if (player.AttachedEntity is { Valid: true } playerEntity &&
            (MetaData(playerEntity).EntityPrototype is not { } proto || proto != GameTicker.AdminObserverPrototypeName))
        {
            shell.ExecuteCommand("aghost");
        }

        // don't interrupt mapping with events or auto-shuttle
        shell.ExecuteCommand("changecvar events.enabled false");
        shell.ExecuteCommand("changecvar shuttle.auto_call_time 0");

        ToggleAutosave(autosaveUid, autosaveName);

        shell.ExecuteCommand($"tp 0 0 {teleportMapId}");
        shell.RemoteExecuteCommand("mappingclientsidesetup");
        DebugTools.Assert(_map.IsPaused(teleportMapId));
    }
}
