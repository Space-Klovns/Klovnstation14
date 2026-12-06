# Facility announcements on the raid map (station form: a "<sender> Announcement:" header, then the line).

# The header's sender.
ks-extraction-announce-sender = Site Containment

# The purge's lead-up, at 3:00, 1:00 and 0:30 left, and the pulse itself.
ks-extraction-announce-purge-minutes = Damping pulse in { $minutes } minutes. Clear the facility.
ks-extraction-announce-purge-minute = Damping pulse in one minute. Clear the facility.
ks-extraction-announce-purge-seconds = Damping pulse in { $seconds } seconds. Containment accepts no liability for personnel remaining.
ks-extraction-announce-purge-now = Damping pulse discharged.

# The Redacted arrive: with the power cut by them, and when it was already down.
ks-extraction-announce-response-isolation = Unscheduled phase-lock at the resonator. Facility power withdrawn.
ks-extraction-announce-response-lock = Unscheduled phase-lock at the resonator.

# The Redacted switch the power back on from the core.
ks-extraction-announce-power-restored-remote = Facility power restored by remote command.

# The Redacted's early-purge override at the core: wind-up begins, countdown shortened, override stopped.
ks-extraction-announce-override-request = Damping override requested at resonator control.
ks-extraction-announce-override-running = Damping override accepted. Pulse in { $minutes } min { $seconds } s.
ks-extraction-announce-override-lifted = Damping override withdrawn. Pulse in { $minutes } min { $seconds } s.

# Contractors cut or restore the generator plant's power.
ks-extraction-announce-power-lost = Containment bus offline. Gates, fields and lighting are unpowered.
ks-extraction-announce-power-restored = Containment bus online.
