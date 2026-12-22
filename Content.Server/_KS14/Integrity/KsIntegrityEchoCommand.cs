using Content.Shared._KS14.Integrity;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._KS14.Integrity;

/// <summary>
///     The console command a client sends beside each integrity report, carrying the challenge's nonce. It records
///         that the command arrived, and does and prints nothing else: what matters is whether a client that
///         sent a report could also send this.
/// </summary>
/// <remarks>
///     The reference cheat launcher drops outgoing console commands that do not start with one of sixteen words.
///         <c>KsIntegrityProtocolTest</c> fails if this command's name ever starts with one.
/// </remarks>
[AnyCommand]
public sealed partial class KsIntegrityEchoCommand : LocalizedCommands
{
    [Dependency] private KsIntegrityServerManager _integrityManager = default!;

    public override string Command => KsIntegrityProtocol.EchoCommand;

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is not { } session || args.Length != 1)
            return;

        _integrityManager.RecordEcho(session, args[0]);
    }
}
