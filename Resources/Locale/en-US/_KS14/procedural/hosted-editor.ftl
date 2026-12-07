cmd-ksprocgen_host_editor-desc = Open the hosted procgen mapper window for a painted grid.
cmd-ksprocgen_host_editor-help = Usage: ksprocgen_host_editor <grid-net-entity> <host-key>

ks-procgen-hosted-title = Hosted procgen staging
ks-procgen-hosted-host = Host: { $host }
ks-procgen-hosted-area = Painted area
ks-procgen-hosted-area-item = { $id } ({ $cells } cells, { $entrances } entrances)
ks-procgen-hosted-area-empty = No painted areas with entrances.
ks-procgen-hosted-area-limit = Showing the first 128 areas with entrances.
ks-procgen-hosted-seed = Seed
ks-procgen-hosted-actor = Access-check actor entity ID (optional)
ks-procgen-hosted-refresh = Refresh areas
ks-procgen-hosted-stage = Stage draft
ks-procgen-hosted-cancel = Cancel
ks-procgen-hosted-phase-idle = Ready
ks-procgen-hosted-phase-queued = Queued
ks-procgen-hosted-phase-checking = Checking candidates
ks-procgen-hosted-phase-cancelling = Cancelling
ks-procgen-hosted-phase-staged = Staged draft checked
ks-procgen-hosted-phase-cancelled = Staging cancelled
ks-procgen-hosted-phase-failed = Staging failed
ks-procgen-hosted-result = { $phase } ({ $issue })
ks-procgen-hosted-invalid-seed = Enter an integer seed from -2147483648 to 2147483647.
ks-procgen-hosted-invalid-actor = Enter a network entity ID or leave it blank.
ks-procgen-hosted-fingerprint = Staged scene fingerprint
ks-procgen-hosted-attempt = Candidate { $number } / { $issue } / { $allocations } staging allocations
ks-procgen-hosted-accepted = accepted
ks-procgen-hosted-layout = Configuration { $configuration } / { $rooms } rooms / { $ports } entrance ports
ks-procgen-hosted-observation = { $label }: { $count } ({ $issue })
ks-procgen-hosted-observation-missing = { $label }: not checked
ks-procgen-hosted-observation-access = Access ports
ks-procgen-hosted-observation-atmos = Verified atmosphere cells
ks-procgen-hosted-observation-electricity = Observed electrical networks
ks-procgen-hosted-observation-lighting = Lit cells
ks-procgen-hosted-observation-actor = Actor access networks
ks-procgen-hosted-power-source = Generator entity ID for power trial
ks-procgen-hosted-operate = Run power trial
ks-procgen-hosted-phase-operating = Trial running
ks-procgen-hosted-phase-operated = Trial complete
ks-procgen-hosted-invalid-source = Enter the network entity ID of a generator on the painted grid.
ks-procgen-hosted-power-summary = Power trial over { $samples } ticks / { $met } of { $loads } loads met / { $sourceBacked } sustained by the selected source
ks-procgen-hosted-operating-light-window = Lighting and powered fixtures met targets on { $met } ticks / { $sampled } of { $total } ticks measured
ks-procgen-hosted-operating-light-coverage = Latest lighting check / { $lit } of { $cells } sampled floor cells lit / { $met } of { $rooms } rooms met their targets
ks-procgen-hosted-operating-light-emitters = { $emitting } of { $total } generated powered fixtures emitting
ks-procgen-hosted-operating-door = { $door } ({ $x }, { $y }) / { $result } / { $ticks } ticks
ks-procgen-hosted-operating-door-port = Entrance { $port }
ks-procgen-hosted-operating-door-generated = Generated door
ks-procgen-hosted-operating-gas = Atmosphere / { $result } / { $ticks } ticks observed (minimum { $required }) / { $cycles } native cycles verified
ks-procgen-hosted-operating-gas-domain = { $domain } / { $cells } tiles / { $moles } mol at last sample / peak per-tile deviations { $pressure } kPa, { $temperature } K, { $fraction } mole fraction
ks-procgen-hosted-operating-gas-stable = Stable at rest
ks-procgen-hosted-observe-gas = Check atmosphere
ks-procgen-hosted-operating-door-observed = Opened, crossed and resealed
ks-procgen-hosted-operating-light-issue = Lighting check ({ $issue })
ks-procgen-hosted-operating-light-room =
    { $room } / { $lit } of { $cells } floor cells lit / target { $required }{ $missing ->
        [0] { "" }
        *[other] { " / " }{ $missing } more needed
    }
