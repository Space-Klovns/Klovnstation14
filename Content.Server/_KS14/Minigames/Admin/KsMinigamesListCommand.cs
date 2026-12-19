using System.Linq;
using Content.Server.Administration;
using Content.Shared._KS14.Minigames;
using Content.Shared.Administration;
using Robust.Shared.Console;
using Robust.Shared.Network;

namespace Content.Server._KS14.Minigames.Admin;

[AdminCommand(AdminFlags.Moderator)]
public sealed class KsMinigamesListCommand : KsMinigameAdminCommand
{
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
                ("minigame", lobby.Comp.Minigame.Id),
                ("host", NameOf(lobby.Comp.Host)),
                ("phase", $"{lobby.Comp.Phase}"),
                ("members", string.Join(", ", lobby.Comp.Members.Select(NameOf))),
                ("ready", lobby.Comp.Ready.Count),
                ("total", lobby.Comp.Members.Count),
                ("settings", Summarise(lobby.Comp.Settings))));
        }
    }

    private string NameOf(NetUserId user)
        => PlayerManager.TryGetSessionById(user, out var session) ? session.Name : user.ToString();

    private string Summarise(Dictionary<string, string> settings)
    {
        return settings.Count == 0
            ? Loc.GetString("cmd-ks_minigames_list-no-settings")
            : string.Join(", ", settings.Select(setting => $"{setting.Key}={setting.Value}"));
    }
}
