cmd-ks_minigames_list-desc = Lists every minigame lobby.
cmd-ks_minigames_list-help = Usage: { $command }
cmd-ks_minigames_list-none = There are no minigame lobbies.
cmd-ks_minigames_list-line = #{ $id } { $minigame } | host { $host } | { $phase } | members ({ $ready }/{ $total } ready): { $members } | { $settings }
cmd-ks_minigames_list-no-settings = default settings
cmd-ks_minigames_list-phase-gathering = Gathering
cmd-ks_minigames_list-phase-ingame = In game
cmd-ks_minigames_list-phase-ending = Ending

cmd-ks_minigame_close-desc = Closes a minigame lobby. A running match ends and everyone is returned.
cmd-ks_minigame_close-help = Usage: { $command } <lobby id>
cmd-ks_minigame_close-done = Closed lobby #{ $id }.

cmd-ks_minigame_kick-desc = Removes a player from a minigame lobby, in any phase.
cmd-ks_minigame_kick-help = Usage: { $command } <lobby id> <player>
cmd-ks_minigame_kick-done = Removed { $name } from lobby #{ $id }.

cmd-ks_minigame_start-desc = Force-starts a gathering lobby, as if its host pressed Start. The usual start checks apply.
cmd-ks_minigame_start-help = Usage: { $command } <lobby id>
cmd-ks_minigame_start-done = Lobby #{ $id } will start shortly.

cmd-ks_minigame_end-desc = Ends a running match now, with no winner.
cmd-ks_minigame_end-help = Usage: { $command } <lobby id>
cmd-ks_minigame_end-done = Ended the match of lobby #{ $id }.

cmd-ks_minigame_create-desc = Creates a lobby you host, ignoring the creation cooldown and the lobby limits. You must be a ghost.
cmd-ks_minigame_create-help = Usage: { $command } <minigame id>
cmd-ks_minigame_create-hint = Minigame id
cmd-ks_minigame_create-done = Created lobby #{ $id }.

cmd-ks_minigame_resetcooldown-desc = Clears a player's lobby creation cooldowns.
cmd-ks_minigame_resetcooldown-help = Usage: { $command } <player>
cmd-ks_minigame_resetcooldown-done = Cleared { $count } running { $count ->
    [one] cooldown
   *[other] cooldowns
} of { $name }.

cmd-ks-minigame-admin-wrong-args = Wrong number of arguments. { $help }
cmd-ks-minigame-admin-bad-lobby = "{ $value }" is not a lobby id.
cmd-ks-minigame-admin-no-player = There is no player named { $name }.
cmd-ks-minigame-admin-player-only = Only a player can run this.
cmd-ks-minigame-admin-lobby-hint = Lobby id
cmd-ks-minigame-admin-player-hint = Player
