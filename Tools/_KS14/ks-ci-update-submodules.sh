#!/usr/bin/env bash
# For CI: `git submodule update --init` with the arguments given, stopped and tried again if it takes too long. It takes
# seconds, but a clone now and then hangs for as long as the job may run, whatever git's own low speed limit.

ATTEMPTS=3
LIMIT="${KS_SUBMODULE_TIMEOUT:-4m}"

for ((attempt = 1; attempt <= ATTEMPTS; attempt++)); do
    # Signals git's children too. Git removes a clone it was stopped in the middle of.
    timeout --kill-after=20s "$LIMIT" git submodule update --init "$@" && exit 0
    echo "::warning::Updating submodules failed or took longer than $LIMIT (attempt $attempt of $ATTEMPTS)"
done

exit 1
