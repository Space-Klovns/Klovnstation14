---
name: agent-docs
description: How to change the agent docs in this repo - CONTRIBUTING.md (CLAUDE.md) and the skills under .claude/skills - without losing rules or adding text that goes stale. What belongs in CLAUDE.md versus a skill, stubs, the Skills table, what never to pin (versions, line numbers, measurements), cutting versus rewriting, checking old against new rule by rule, the reference checker, and review by a fresh agent. Use when adding, moving, shortening or rewording anything in CONTRIBUTING.md or a SKILL.md, adding a skill, or reviewing such a change.
---

# Changing the agent docs

`CLAUDE.md` is a symlink to `CONTRIBUTING.md`. Every agent loads it whole on every turn, so each line costs on every
turn of every session. Skills cost nothing until opened, and agents rarely open one unless something tells them to.
Both facts drive everything below.

## What goes where

- **CLAUDE.md**: rules most changes need (layout, markers, naming, YAML style, build and test configurations), and a
  stub for every rule that lives in a skill.
- **A skill**: detail for one area or one kind of work, read before working in it.
- **A stub** is a few sentences in CLAUDE.md that keep **every trap that fails silently** (no build error, no log, no
  failing test) and end by naming the skill. An agent that reads only the stub must not act wrongly. It may act less
  well.
- **The Skills table** at the top of CLAUDE.md is the only reliable way a skill gets read. A new skill gets a row whose
  left column names the *work* that needs it, in the words an agent would use while doing that work ("raising an event",
  "any cvar"), not the skill's topic. A skill without a row is a skill nobody reads.
- A skill's frontmatter `description` says what it covers and "Use when ..." with concrete triggers and symptoms.

## Never pin what changes on its own

Don't write facts that become false without anyone touching the doc. They rot silently and read as authoritative.

| Don't pin | Write instead |
| --- | --- |
| Versions (`v297.0.1`), "currently ..." | The command that reads it (`git -C RobustToolbox describe --tags`) |
| Line numbers (`File.cs:123`) | The file and the member name (`SpriteSystem.Render.cs`, `HandleShaderLayer`) |
| Measurements: timings, sizes, percentages, counts | The lesson, or a proportion in words ("most of its allocations") |
| A cvar key or other live value used only to illustrate | A placeholder (`'<cvar name>'`) |
| Tuning numbers from prototypes | Where to read them |

Keep these. They are worth what they cost:

- **Pattern examples** (a handler signature, a marker comment, a partial). They teach a convention, not a fact about the
  code, and go stale only if the API changes. Agents copy a concrete example far more reliably than prose.
- **Pointers to real code** (`KsReconnectReleasesOldWorldTest`, `SharedRevolutionarySystem.DirtyRevComps`): the cheapest
  way for an agent to find a working reference. Unlike a number, a stale name fails loudly, and the checker below finds
  it.

## Cut, don't rewrite

Shortening a section by rewriting it from scratch drops qualifiers that change how a rule applies ("bar the semicolon",
"in any case", "comment why") and silently reorders precedence lists. So:

1. Cut from the original text: delete words, merge sentences, turn parallel prose into a table. Keep every qualifier
   unless you have decided it is wrong.
2. Move whole sections into skills verbatim, then write the stub.
3. **Diff old against new, rule by rule** (`git diff -U0 CONTRIBUTING.md`) before committing. For each removed line,
   find where its rule now lives: the same file, a stub, or a skill. Anything that lives nowhere is lost.
4. When a skill or section moves, grep the other skills for citations of it (`grep -rn '§4' .claude/skills`) and
   repoint them at the new home by name.

## Check and review

- Run `python3 Tools/_KS14/ks_check_doc_references.py`: it lists every backticked type, member, test or path in these docs and `Klovn/Docs`
  that no longer exists in the repository. Fix or remove each one. A placeholder it flags goes in its `IGNORED` set. CI runs it on every PR touching the docs, `Content.*`, prototypes or the engine pin (`ks-doc-references.yml`), so a rename in code fails until the docs follow; without the private modules checked out (fork PRs) misses only warn.
- Have an agent with **no context of the change** review it strictly, reading as the agent that must follow the docs:
  lost or weakened rules (against `git diff`), contradictions between CLAUDE.md, stubs and skills, triggers missing from
  the Skills table, wrong section references, and examples that mislead. Ask for findings ranked with a concrete fix,
  and check its surprising claims against the code before acting on them.
- Doc-only changes build nothing, so the checker and the review are the verification.
