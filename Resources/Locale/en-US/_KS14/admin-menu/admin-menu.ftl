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
ks-admin-menu-players-shared-tooltip = Another account last connected from the same address ({ $address }) or hardware ({ $hwid }).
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
