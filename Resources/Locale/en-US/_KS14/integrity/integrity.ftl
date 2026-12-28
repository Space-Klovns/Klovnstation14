cmd-kssync-desc = Confirms this client's session with the server. The game sends it by itself.
cmd-kssync-help = Usage: kssync <code>

cmd-ksintegritycheck-desc = Shows what the anticheat makes of a player, and checks their client again.
cmd-ksintegritycheck-help = Usage: ksintegritycheck <username>
cmd-ksintegritycheck-hint = <username>
cmd-ksintegritycheck-status = { $player }: { $status }
cmd-ksintegritycheck-evidence = Found: { $evidence }
cmd-ksintegritycheck-challenged = Sent a new check. Anything new it finds is announced to admins.
cmd-ksintegritycheck-not-challenged = No new check was sent: the anticheat is off, the player is exempt, or a check is already under way.

ks-integrity-alert-flagged = { $player } is running a MODIFIED CLIENT, most likely to cheat. Found: { $evidence }
ks-integrity-alert-suspicious = { $player }'s client is behaving suspiciously. This is not proof. Found: { $evidence }
ks-integrity-alert-no-response = { $player }'s client has stopped answering anticheat checks. It may be lag, or a client that blocks them.
ks-integrity-alert-incomplete = { $player }'s client keeps answering anticheat checks without running all of them. It may just be slow. This is not evidence of cheating.
ks-integrity-alert-wrap = [bold]ANTICHEAT: { $message }[/bold]

ks-integrity-player-tab-header = Anticheat
ks-integrity-player-tab-tooltip = What the anticheat makes of the player's client. Hover over a player for what was found.
ks-integrity-player-tab-evidence = Anticheat found: { $evidence }

ks-integrity-status-disabled = Off
ks-integrity-status-exempt = Exempt
ks-integrity-status-clean = Clean
ks-integrity-status-pending = Pending
ks-integrity-status-incomplete = Incomplete
ks-integrity-status-no-response = No response
ks-integrity-status-suspicious = Suspicious
ks-integrity-status-flagged = Modified
