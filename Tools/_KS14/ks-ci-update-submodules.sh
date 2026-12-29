#!/usr/bin/env bash
# For CI: `git submodule update --init` with the arguments given, stopped and tried again if it takes too long. It takes
# seconds, but a clone now and then hangs for as long as the job may run, whatever git's own low speed limit.

if [ -z "$CI" ]; then
    echo "For CI only: it throws away uncommitted changes in submodules. Use git submodule update --init." >&2
    exit 1
fi

ATTEMPTS=3
LIMIT="${KS_SUBMODULE_TIMEOUT:-4m}"

for ((attempt = 1; attempt <= ATTEMPTS; attempt++)); do
    # Signals git's children too. Without --force, git takes a submodule it was stopped in the middle of checking out for
    # done, and succeeds without its files.
    timeout --kill-after=20s "$LIMIT" git submodule update --init --force "$@" && exit 0
    echo "::warning::Updating submodules failed or took longer than $LIMIT (attempt $attempt of $ATTEMPTS)"

    # Left behind by a git that had to be killed.
    find "$(git rev-parse --git-dir)" -name '*.lock' -type f -delete
done

exit 1
