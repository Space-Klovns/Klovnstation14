# The F7 admin menu (Content.Client/_KS14/Administration/AdminMenu)
ks-admin-menu-unknown = Unknown

ks-admin-menu-round-section = Round
ks-admin-menu-round-controls = Round controls
ks-admin-menu-round-id = Round ID
ks-admin-menu-round-preset = Preset
ks-admin-menu-round-run-level = Phase
ks-admin-menu-round-time = Round time
ks-admin-menu-round-players = Players
ks-admin-menu-round-logs = Admin logs
ks-admin-menu-round-logs-needs-flag = Reading the admin logs needs the Logs permission.
ks-admin-menu-round-no-preset = None chosen
ks-admin-menu-round-preset-value = { $title } ({ $id })
ks-admin-menu-round-level = { $level ->
    [lobby] In the lobby
    [inround] Round in progress
   *[postround] Round over
}
ks-admin-menu-round-players-value = { $online } online, { $total } this round

# The Players page (Content.Client/_KS14/Administration/AdminMenu/Players)
ks-admin-menu-players-first-seen = First seen
ks-admin-menu-players-connected = Connected
ks-admin-menu-players-notes = Notes
ks-admin-menu-players-bans = Bans
ks-admin-menu-players-address = IP
ks-admin-menu-players-links = Links
ks-admin-menu-players-pending = …
ks-admin-menu-players-offline = Offline
ks-admin-menu-players-refresh = Ask the server again for first seen, notes, bans and shared connections.
ks-admin-menu-players-first-seen-tooltip = First seen { $time } UTC
ks-admin-menu-players-shared-header-tooltip = Shares a connection with another account.
ks-admin-menu-players-shared-address = { $count ->
    [one] One other account last connected from the same address.
   *[other] { $count } other accounts last connected from the same address.
}
ks-admin-menu-players-shared-hwid = { $count ->
    [one] One other account last connected with the same hardware.
   *[other] { $count } other accounts last connected with the same hardware.
}
ks-admin-menu-players-shared-with = Shared with: { $names }
ks-admin-menu-players-notes-tooltip = { $notes ->
    [one] 1 note
   *[other] { $notes } notes
}, { $watchlists ->
    [one] 1 watchlist entry
   *[other] { $watchlists } watchlist entries
}, { $messages ->
    [one] 1 message
   *[other] { $messages } messages
}
ks-admin-menu-players-bans-tooltip = { $servers ->
    [one] 1 server ban
   *[other] { $servers } server bans
}, { $roles ->
    [one] 1 role ban
   *[other] { $roles } role bans
}
ks-admin-menu-players-bans-tooltip-last = { ks-admin-menu-players-bans-tooltip }. Latest, #{ $id }: { $reason }

ks-admin-menu-duration-days = { $days }d { $hours }h
ks-admin-menu-duration-hours = { $hours }h { $minutes }m
ks-admin-menu-duration-minutes = { $minutes }m

ks-admin-menu-link-orbit = Orbit this player.
ks-admin-menu-link-jump = Teleport to this player.
ks-admin-menu-link-panel = Open the player panel.
ks-admin-menu-link-logs = Open the admin logs on this player.
ks-admin-menu-link-notes = Open this player's notes.
ks-admin-menu-link-bans = Open this player's ban list.
ks-admin-menu-link-no-entity = they have no body in the game
ks-admin-menu-link-orbit-needs-ghost = you are not a ghost
ks-admin-menu-link-unavailable = { $link } Unavailable: { $reason }.
ks-admin-menu-players-shared-click = Click to look through all of its past connections.
ks-admin-menu-players-details-title = Shared connections: { $player }
ks-admin-menu-players-details-address = { $count ->
    [one] 1 other account connected from the same address.
   *[other] { $count } other accounts connected from the same address.
}
ks-admin-menu-players-details-hwid = { $count ->
    [one] 1 other account connected with the same hardware.
   *[other] { $count } other accounts connected with the same hardware.
}
ks-admin-menu-players-details-more = ...and { $count } more.

# The Bans page (Content.Client/_KS14/Administration/AdminMenu/Bans)
ks-admin-menu-bans-tab = Bans
ks-admin-menu-bans-search = Ban number, player, admin or reason
ks-admin-menu-bans-refresh = Read the list again.
ks-admin-menu-bans-user-chip = Player: { $player }
ks-admin-menu-bans-user-clear = Show the bans of every player again.
ks-admin-menu-bans-status-all = All
ks-admin-menu-bans-status-active = Active
ks-admin-menu-bans-status-expired = Expired
ks-admin-menu-bans-status-pardoned = Pardoned
ks-admin-menu-bans-empty = No bans match.
ks-admin-menu-bans-previous = Previous page
ks-admin-menu-bans-next = Next page
ks-admin-menu-bans-page = Page { $page } of { $pages }, { $total ->
    [one] 1 ban
   *[other] { $total } bans
}
ks-admin-menu-bans-id = ID
ks-admin-menu-bans-player = Player
ks-admin-menu-bans-reason = Reason
ks-admin-menu-bans-admin = Admin
ks-admin-menu-bans-banned = Banned
ks-admin-menu-bans-expires = Expires
ks-admin-menu-bans-pardoned = Pardoned
ks-admin-menu-bans-round = Round
ks-admin-menu-bans-actions = Actions
ks-admin-menu-bans-permanent = Permanent
ks-admin-menu-bans-no-admin = Unknown
ks-admin-menu-bans-no-player = Address or hardware only
ks-admin-menu-bans-pardoned-by = By { $admin }
ks-admin-menu-bans-time-tooltip = { $time } UTC
ks-admin-menu-bans-reason-click = Click to read the whole reason.
ks-admin-menu-bans-reason-title = Ban #{ $id }
ks-admin-menu-bans-reason-copy = Copy
ks-admin-menu-bans-reason-close = Close
ks-admin-menu-bans-action-reason = Read the whole reason.
ks-admin-menu-bans-action-ids = Show the ban's ids, addresses and hardware ids.
ks-admin-menu-bans-action-panel = Open the banned player's panel.
ks-admin-menu-bans-action-list = Open the banned player's ban list window.
ks-admin-menu-bans-action-pardon = Pardon this ban.
ks-admin-menu-bans-pardon-confirm = Pardon?
ks-admin-menu-bans-pardon-not-found = That ban no longer exists, so nothing was pardoned.
ks-admin-menu-bans-pardon-already = That ban was already pardoned.
ks-admin-menu-bans-pardon-failed = The pardon failed. The ban was not pardoned; try again.
ks-admin-menu-bans-player-tooltip = { $name } ({ $id })
