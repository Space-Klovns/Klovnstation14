using Content.Server.Administration;
using Content.Shared._KS14.Hallucinations;
using Content.Shared.Administration;
using Robust.Server.Player;
using Robust.Shared.Console;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Hallucinations;

/// <summary>
///     Sends one hallucination to one player, whether or not they are in a zone.
/// </summary>
[AdminCommand(AdminFlags.Fun)]
public sealed partial class KsHallucinateCommand : LocalizedEntityCommands
{
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private KsPrivateHallucinationSystem _privateHallucinationSystem = default!;

    public override string Command => "ks_hallucinate";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 2)
        {
            shell.WriteError(Loc.GetString("cmd-ks_hallucinate-invalid-args"));
            return;
        }

        if (!_playerManager.TryGetSessionByUsername(args[0], out var session))
        {
            shell.WriteError(Loc.GetString("cmd-ks_hallucinate-no-player", ("player", args[0])));
            return;
        }

        if (!_prototypeManager.HasIndex<KsHallucinationPrototype>(args[1]))
        {
            shell.WriteError(Loc.GetString("cmd-ks_hallucinate-no-hallucination", ("id", args[1])));
            return;
        }

        shell.WriteLine(Loc.GetString(
            _privateHallucinationSystem.TrySend(session, args[1]) ? "cmd-ks_hallucinate-sent" : "cmd-ks_hallucinate-not-sent",
            ("player", args[0])));
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length switch
        {
            1 => CompletionResult.FromHintOptions(
                CompletionHelper.SessionNames(players: _playerManager),
                Loc.GetString("cmd-ks_hallucinate-player-completion")),
            2 => CompletionResult.FromHintOptions(
                CompletionHelper.PrototypeIDs<KsHallucinationPrototype>(proto: _prototypeManager),
                Loc.GetString("cmd-ks_hallucinate-hallucination-completion")),
            _ => CompletionResult.Empty
        };
    }
}
