using System.Linq;
using Content.Server.Administration;
using Content.Shared._KS14.Minigames;
using Content.Shared.Administration;
using Robust.Shared.Console;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Minigames.Admin;

[AdminCommand(AdminFlags.Moderator)]
public sealed partial class KsMinigamesListCommand : KsMinigameAdminCommand
{
    [Dependency] private IPrototypeManager _prototypeManager = default!;

    public override string Command => "ks_minigames_list";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var lobbies = Lobbies.GetLobbies();
        if (lobbies.Count == 0)
        {
            shell.WriteLine(Loc.GetString("cmd-ks_minigames_list-none"));
            return;
        }

        foreach (var lobby in lobbies.OrderBy(lobby => lobby.Comp.Id))
        {
            shell.WriteLine(Loc.GetString("cmd-ks_minigames_list-line",
                ("id", lobby.Comp.Id),
                ("minigame", Loc.GetString(_prototypeManager.Index(lobby.Comp.Minigame).Name)),
                ("host", NameOf(lobby.Comp.Host)),
                ("phase", PhaseName(lobby.Comp.Phase)),
                ("members", string.Join(", ", lobby.Comp.Members.Select(NameOf))),
                ("ready", lobby.Comp.Ready.Count),
                ("total", lobby.Comp.Members.Count),
                ("settings", Summarise(lobby.Comp.Settings))));
        }
    }

    private string PhaseName(KsMinigamePhase phase)
    {
        return Loc.GetString(phase switch
        {
            KsMinigamePhase.Gathering => "cmd-ks_minigames_list-phase-gathering",
            KsMinigamePhase.InGame => "cmd-ks_minigames_list-phase-ingame",
            _ => "cmd-ks_minigames_list-phase-ending",
        });
    }

    private string Summarise(Dictionary<string, string> settings)
    {
        return settings.Count == 0
            ? Loc.GetString("cmd-ks_minigames_list-no-settings")
            : string.Join(", ", settings.Select(setting => $"{setting.Key}={setting.Value}"));
    }
}
