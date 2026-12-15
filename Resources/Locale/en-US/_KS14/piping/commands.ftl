cmd-ksresolveallpipespawnersongrid-desc = IRREVERSIBLE: deletes every pipe spawner marker on a grid and spawns the real pipes they stand for, right now.
cmd-ksresolveallpipespawnersongrid-help =
    Usage: ksresolveallpipespawnersongrid <gridUid>
    WARNING: this cannot be undone. Every self-shaping pipe spawner on the grid is DELETED and replaced by real pipes
    shaped to their neighbours. It works on maps that have not been initialised, which is the point: the markers
    would otherwise stay markers until map init. Only run it when you want the pipes to be final.

cmd-ksresolveallpipespawnersongrid-invalid-args = Expected exactly one argument: the grid.
cmd-ksresolveallpipespawnersongrid-bad-uid = '{$value}' is not a valid entity id.
cmd-ksresolveallpipespawnersongrid-not-a-grid = {$uid} does not exist or is not a grid.
cmd-ksresolveallpipespawnersongrid-success = Resolved {$count ->
    [one] {$count} pipe spawner
   *[other] {$count} pipe spawners
} on {$grid}: the markers are deleted and the pipes spawned.
cmd-ksresolveallpipespawnersongrid-grid-completion = <gridUid>
