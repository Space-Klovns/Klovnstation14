#!/usr/bin/env python3
"""Check that code names and paths cited in the agent docs still exist.

Scans CONTRIBUTING.md, .claude/skills/*/SKILL.md and Klovn/Docs/*.md for backticked names that
look like code (Ks-prefixed names, ...System/Component/Event/Test/Prototype
types, Type.Member) and repository paths, and reports each one that no longer
appears in the repository. A doc that names something renamed or deleted
sends agents looking for code that isn't there.

Usage: python3 Tools/_KS14/ks_check_doc_references.py   (exit 1 if anything is missing)
"""

import os
import re
import subprocess
import sys

ROOT = subprocess.run(["git", "rev-parse", "--show-toplevel"], capture_output=True, text=True, check=True).stdout.strip()
# Briefs kept for their reasoning, which say themselves that the code has moved on.
HISTORICAL_DOCS = {"fluidmos_plan.md"}
DOCS = ["CONTRIBUTING.md"] + sorted(
    os.path.join(".claude/skills", d, "SKILL.md")
    for d in os.listdir(os.path.join(ROOT, ".claude/skills"))
    if os.path.isfile(os.path.join(ROOT, ".claude/skills", d, "SKILL.md"))) + sorted(
    os.path.join("Klovn/Docs", name) for name in os.listdir(os.path.join(ROOT, "Klovn/Docs"))
    if name.endswith(".md") and name not in HISTORICAL_DOCS)

# Placeholders and generic names used in examples, not claims about the code.
IGNORED = {
    "SomeComponent", "TComp", "TComp1", "TComp2", "TEvent", "MyComponent", "OldClass", "SomeByRefEvent",
    "KsThing", "KsFoo", "KsBar", "KsWidgetUiKey",
    # Counter-examples: names the docs show as wrong on purpose.
    "KsOnGetDrawDepth", "KsOnKsGetDrawDepth", "KsTgui",
}
IGNORED_PATHS = {
    "Effects/podglow.yml", "Maps/_KS14/Test/klovndev.yml", "Prototypes/_KS14/Reagents/Partials/x.yml",
}
# Abbreviations a skill defines for a folder it cites often.
PATH_ALIASES = {"RT/": "RobustToolbox/Robust.Client/UserInterface/"}

CODE_SUFFIXES = ("System", "Component", "Event", "Test", "Tests", "Prototype", "Overlay", "Controller")
IDENT = re.compile(r"^(?:Ks[A-Z]\w*|[A-Z]\w*(?:%s))(?:\.[A-Z]\w*)?$" % "|".join(CODE_SUFFIXES))
PATH = re.compile(r"^/?[\w.\-]+(?:/[\w.\-]+)+\.(?:cs|yml|yaml|swsl|ftl|xaml|md|json|sh|py|targets|props)$")
BACKTICKED = re.compile(r"`([^`\n]+)`")
FENCE = re.compile(r"^```")
CODE_EXTENSIONS = (".cs", ".yml", ".yaml", ".ftl", ".swsl", ".xaml", ".sh", ".py", ".targets", ".props", ".csproj")
SKIPPED_PREFIXES = ("Resources/Maps/", "Resources/Locale/")
WORD = re.compile(r"\w+")


def found_words(words, tracked):
    """The subset of words that occur as whole words in the repository's code and prototype files.

    Reads each file once and collects its words: a git grep for hundreds of fixed strings floods its output with
    common member names (`Owner`) across the map files. Maps are skipped; nothing in the docs is named only there.
    """
    found = set()
    for relative in tracked:
        if not relative.endswith(CODE_EXTENSIONS) or relative.startswith(SKIPPED_PREFIXES):
            continue
        try:
            with open(os.path.join(ROOT, relative), encoding="utf-8", errors="ignore") as handle:
                found.update(words.intersection(WORD.findall(handle.read())))
        except OSError:
            continue
        if found >= words:
            break
    return found


def tracked_files():
    listing = subprocess.run(["git", "ls-files", "--recurse-submodules"],
                             cwd=ROOT, capture_output=True, text=True, check=True).stdout.splitlines()
    return listing


def path_exists(path, tracked):
    for alias, folder in PATH_ALIASES.items():
        if path.startswith(alias):
            path = folder + path[len(alias):]
    path = path.lstrip("/")
    if os.path.exists(os.path.join(ROOT, path)) or os.path.exists(os.path.join(ROOT, "Resources", path)):
        return True
    # A file name with a partial folder: accept it if a tracked file ends with it.
    return any(t == path or t.endswith("/" + path) for t in tracked)


def main():
    references = []  # (doc, line number, kind, token)
    for doc in DOCS:
        in_fence = False
        with open(os.path.join(ROOT, doc), encoding="utf-8") as handle:
            for number, line in enumerate(handle, 1):
                if FENCE.match(line.strip()):
                    in_fence = not in_fence
                    continue
                if in_fence:
                    continue
                for token in BACKTICKED.findall(line):
                    token = token.strip().rstrip("()")
                    if "<" in token or "..." in token or "*" in token:
                        continue
                    if token in IGNORED_PATHS:
                        continue
                    if PATH.match(token):
                        references.append((doc, number, "path", token))
                    elif IDENT.match(token) and token.split(".")[0] not in IGNORED:
                        references.append((doc, number, "name", token))

    names = {part for _, _, kind, token in references if kind == "name" for part in token.split(".")}
    words = names | {name + "Component" for name in names}
    tracked = tracked_files()
    found = found_words(words, tracked)
    path_cache = {}
    missing = []
    for doc, number, kind, token in references:
        if kind == "name":
            # A component may be cited by its YAML name.
            ok = token + "Component" in found or all(part in found for part in token.split("."))
        else:
            if token not in path_cache:
                path_cache[token] = path_exists(token, tracked)
            ok = path_cache[token]
        if not ok:
            missing.append(f"{doc}:{number}: {kind} `{token}` not found")

    absent = absent_submodules()
    github = os.environ.get("GITHUB_ACTIONS") == "true"
    for entry in missing:
        if github:
            doc, number, message = entry.split(":", 2)
            level = "warning" if absent else "error"
            print(f"::{level} file={doc},line={number}::{message.strip()}")
        else:
            print(entry)
    print(f"{len(references)} references checked, {len(missing)} missing", file=sys.stderr)
    if missing and absent:
        # Names defined only in a module that isn't checked out look missing; a miss can't be told from that.
        print("Not failing: these submodules aren't checked out, so names defined in them can't be found: "
              + ", ".join(absent), file=sys.stderr)
        return 0
    return 1 if missing else 0


def absent_submodules():
    """Submodules listed in .gitmodules whose folder is empty or missing (not checked out)."""
    listing = subprocess.run(["git", "config", "-f", ".gitmodules", "--get-regexp", r"^submodule\..*\.path$"],
                             cwd=ROOT, capture_output=True, text=True).stdout.splitlines()
    absent = []
    for line in listing:
        path = line.split(" ", 1)[1]
        folder = os.path.join(ROOT, path)
        if not os.path.isdir(folder) or not os.listdir(folder):
            absent.append(path)
    return absent


if __name__ == "__main__":
    sys.exit(main())
