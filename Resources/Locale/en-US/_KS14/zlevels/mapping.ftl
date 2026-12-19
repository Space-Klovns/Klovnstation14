cmd-zlevel_savestack-desc = Saves every z-level of a stack to one file, with the links between them. Will not save a post-init map unless forced.
cmd-zlevel_savestack-help = Usage: {$command} <MapID> <Path> [force]
cmd-zlevel_savestack-hint-map = <MapID>
cmd-zlevel_savestack-hint-path = <Path>
cmd-zlevel_savestack-hint-force = [bool]
cmd-zlevel_savestack-not-exist = Target map does not exist.
cmd-zlevel_savestack-init-warning = Attempted to save a stack with a post-init map without forcing the save.
cmd-zlevel_savestack-attempt = Attempting to save {$count} map(s) to {$path}.
cmd-zlevel_savestack-success = Stack successfully saved.
cmd-zlevel_savestack-error = Could not save the stack! See server log for details.

cmd-zlevel_loadstack-desc = Loads the maps of a stack file, linked as they were saved. The maps are paused and not map-initialised.
cmd-zlevel_loadstack-help = Usage: {$command} <Path>
cmd-zlevel_loadstack-hint-path = <Path>
cmd-zlevel_loadstack-success = Loaded {$path}. Map ids, bottom to top: {$mapIds}.
cmd-zlevel_loadstack-error = Could not load the stack! See server log for details.

cmd-zlevel_mapping-desc = Loads a stack file and starts mapping on its bottom z-level, as the mapping command does.
cmd-zlevel_mapping-help = Usage: {$command} <Path>
cmd-zlevel_mapping-hint-path = <Path>
cmd-zlevel_mapping-success = Loaded {$path} for mapping. Map ids, bottom to top: {$mapIds}.
