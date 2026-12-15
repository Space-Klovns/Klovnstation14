#!/usr/bin/env bash
# Checks that every _KsModule* submodule pointer a change moves names a commit that is on that module's main branch.
#
# Why: a pointer to a commit that isn't on the module's main (a feature-branch commit, or one a squash/rebase merge
# replaced with a new hash) works for its author and fails for everyone else. See CONTRIBUTING.md, "Changing a submodule".
#
# Usage: Tools/_KS14/ks-check-submodule-pointers.sh <base-ref> [head-ref=HEAD]
#   e.g. Tools/_KS14/ks-check-submodule-pointers.sh origin/master
# Needs the GitHub CLI (`gh`), authenticated with access to the private module repositories (GH_TOKEN works).
# Exit codes: 0 all pointers fine (or none moved), 1 a pointer is bad, 2 the check could not run.
set -euo pipefail

base="${1:?usage: $0 <base-ref> [head-ref]}"
head="${2:-HEAD}"

command -v gh >/dev/null || { echo "gh (GitHub CLI) is required." >&2; exit 2; }
cd "$(git rev-parse --show-toplevel)"

# .gitmodules key for a submodule path, e.g. Resources/Audio/_KsModule -> "Resources/Audio/_KsModule" (the name).
module_name() {
    git config -f .gitmodules --get-regexp '^submodule\..*\.path$' \
        | awk -v path="$1" '$2 == path { sub(/^submodule\./, "", $1); sub(/\.path$/, "", $1); print $1 }'
}

bad=0
checked=0
# ":<old mode> <new mode> <old sha> <new sha> <status>\t<path>"; mode 160000 is a submodule.
while read -r _ new_mode _ new_sha status path; do
    [[ "$new_mode" == "160000" && "$path" == *_KsModule* ]] || continue
    [[ "$status" == D* ]] && continue

    name="$(module_name "$path")"
    [[ -n "$name" ]] || { echo "::error::$path is not in .gitmodules." >&2; exit 2; }
    url="$(git config -f .gitmodules "submodule.$name.url")"
    branch="$(git config -f .gitmodules "submodule.$name.branch" || echo main)"
    slug="$(sed -E 's#^.*github\.com[:/]##; s#\.git$##' <<<"$url")"

    checked=$((checked + 1))
    # "identical" or "behind" means new_sha is an ancestor of (or is) the branch tip. Anything else is not on it.
    if ! compare="$(gh api "repos/$slug/compare/$branch...$new_sha" --jq .status 2>/dev/null)"; then
        compare="not found on $slug"
    fi

    case "$compare" in
        identical|behind)
            echo "ok: $path -> ${new_sha:0:11} is on $slug@$branch" ;;
        *)
            bad=1
            echo "::error file=$path::$path points at ${new_sha:0:11}, which is not on $slug@$branch ($compare). Merge the module PR with a MERGE COMMIT (not squash or rebase) first, then point this PR at the commit it produced." ;;
    esac
done < <(git diff --raw --no-abbrev "$base" "$head")

echo "Checked $checked moved module pointer(s)."
exit "$bad"
