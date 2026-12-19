using Content.Server.Administration;
using Content.Shared._KS14.Integrity;
using Content.Shared.Administration;
using Robust.Server.Player;
using Robust.Shared.Console;

namespace Content.Server._KS14.Integrity;

/// <summary>
///     Tells an admin what the integrity checks make of a player, and checks them again now.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed partial class KsIntegrityCheckCommand : LocalizedCommands
{
    [Dependency] private KsIntegrityServerManager _integrityManager = default!;
    [Dependency] private IKsIntegrityPolicy _policy = default!;
    [Dependency] private IPlayerManager _playerManager = default!;

    public override string Command => "ksintegritycheck";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1)
        {
            shell.WriteError(Loc.GetString("shell-wrong-arguments-number"));
            return;
        }

        if (!_playerManager.TryGetSessionByUsername(args[0], out var session))
        {
            shell.WriteError(Loc.GetString("shell-target-player-does-not-exist"));
            return;
        }

        shell.WriteLine(Loc.GetString("cmd-ksintegritycheck-status",
            ("player", session.Name),
            ("status", Loc.GetString(KsIntegrityStatusNames.Get(_policy.GetStatus(session.UserId))))));

        var evidence = _policy.GetEvidence(session.UserId);
        if (evidence.Length > 0)
            shell.WriteLine(Loc.GetString("cmd-ksintegritycheck-evidence", ("evidence", evidence)));

        shell.WriteLine(Loc.GetString(_integrityManager.ChallengeNow(session)
            ? "cmd-ksintegritycheck-challenged"
            : "cmd-ksintegritycheck-not-challenged"));
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length == 1
            ? CompletionResult.FromHintOptions(CompletionHelper.SessionNames(), Loc.GetString("cmd-ksintegritycheck-hint"))
            : CompletionResult.Empty;
    }
}
