using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._KS14.ClientBench;

/// <summary>
///     Puts the user in a client benchmark scene, in godmode for good. The benchmark client runs it by itself.
/// </summary>
[AdminCommand(AdminFlags.Debug)]
public sealed partial class KsClientBenchSceneCommand : LocalizedEntityCommands
{
    [Dependency] private KsClientBenchSystem _clientBenchSystem = default!;

    public override string Command => "ksclientbenchscene";
    public override string Description => "Teleports you beside an entity on the station and surrounds you with wandering mobs. Leaves you in godmode.";
    public override string Help => $"{Command} <prototype to stand by> <mob count>";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 2 || !int.TryParse(args[1], out var mobs) || shell.Player?.AttachedEntity is not { } playerUid)
        {
            shell.WriteError(Help);
            return;
        }

        if (!_clientBenchSystem.TrySetScene(playerUid, args[0], mobs))
            shell.WriteError($"No {args[0]} with free tiles around it on the station.");
    }
}
