---
name: director
description: Orchestrate subagents on a large multi-part task, choosing the model and effort for each, including non-Claude models through opencode with the user's permission. Use only when the user asks; you may suggest it for a large task that splits into areas.
---

# Director mode

> **Use at the user's discretion.** Orchestration spends tokens on several agents at once. Don't enter this mode on
> your own judgement. You may *recommend* it when a task is large and splits cleanly into areas (a spec, several
> milestones, a bug queue), then wait for the user to ask.

You plan, dispatch, review, commit and report. Subagents read code, write code, build and test.

## What this mode is for

Two goals, in this order. When a rule below doesn't cover a case, decide by them.

1. **Quality of what ships.** The work does what the user asked, is proven by tests seen to fail, and is code the
   next person can read: each thing lives where a reader would look for it, and no method needs a diagram. A
   feature that works but is tangled is not done.
2. **Cost.** Every turn of an agent re-reads its whole context, so the cost of work is roughly its context size
   times its turn count: an agent that ends at 200k costs far more than two that end at 100k, because its last
   turns, at full size, cost the most. The same holds for you, and your context is the largest in the session, so
   every wake-up of yours is expensive.

Cost rules never justify lower quality. They cut waste that buys nothing: re-reading, logs nobody needs, idle
wake-ups, an expensive model on work a cheaper one does as well. If following a cost rule would mean skipping a
proof, a review or a needed reshaping of code, the cost rule gives way.

## Budgets

An agent doesn't start empty: its tools, `CLAUDE.md` and the skill list come first, and they grow with the repository. Read
that **starting size** once per task, off the first agent's first turn (below), and count from it:

| | Tokens over the starting size |
| --- | --- |
| The size a task is cut to fit | 80k |
| The agent writes its handover and stops, on its own | 140k |
| You stop it and replace it | 170k |

Work out the three totals and write them in `addendum.md`; prompts and the watcher use the totals.

- A task that won't fit in that is two tasks. Split it before dispatch, not at the cap.
- The budgets apply to every agent, read-only ones included. A design agent told to "audit the area" reads to
  250k before writing a word: give it named files and numbered questions, never a territory. **At most three
  questions per design agent**; a fourth goes to a second agent, in parallel. A design names files, types and
  tests, and leaves out what the implementer finds by reading them.
- An agent's size is the last `"cache_read_input_tokens"` in its output file:
  `grep -o '"cache_read_input_tokens":[0-9]*' <file> | tail -1`. Its starting size is its first turn's
  cache creation and read together: `grep -o '"cache_[a-z]*_input_tokens":[0-9]*' <file> | head -2`, summed. Never read the output file itself.

**Your own context** is the largest in the session and every wake-up re-reads it: agent reports, notifications,
and turns that end with no reply. Keep it small:

- **A fresh session per round.** Once a round of user requests is committed, the next round starts in a new
  session that reads `addendum.md`, `handover.md` and the designs, not in this one. Otherwise `/compact` between
  rounds.
- **Read files, not logs.** Take result lines and report files; never page through a diff or a log you can grep.
- **Your model is the user's choice.** Dispatching, reading reports and committing need no Opus: when a session is
  mostly implementation against accepted designs, suggest the user runs the director on Sonnet.

## Setup (once per task)

In the scratchpad, before any dispatch:

- `addendum.md`: the decisions log. Every user ruling, verbatim where it is a request or a correction, and every
  deviation from the spec, numbered (`§C.12`) so prompts can cite them. It overrides the spec; `CLAUDE.md`
  overrides both. Append a ruling the moment you get it: after a context summary it is the only record.
- `design-<area>.md`: one per area, written by its design agent and accepted by you. Implementers read the design
  and the cited addendum sections, not your retelling, because a retelling drops detail.
- `handover.md`: known gaps and follow-ups for the final report. Append as they surface, so the report is written
  from a list and not from memory.
- `watch-sizes.sh`: the context watcher (*Agent lifetime*).

Then, if `command -v opencode` finds it and the task has work fit for it, ask about non-Claude models (*Non-Claude
models*). Asking once, here, is strongly recommended: it can save much of the implementation cost.

The scratchpad is under `/tmp` and a reboot wipes it. After every batch of rulings or designs, copy these files to
`~/.claude/projects/<project>/<session>/scratch-backup/`.

**Ask the user** about anything that is balance, art, licence, scope or feel, before it is built. They would
rather be asked than find a guess baked in. Batch questions: up to 4 per call, each with your recommended option
first. Everything else you decide yourself and record in the addendum.

## Models

The model is chosen by one question: **can the judgement the task needs be written down before it starts?**

| Work | Model, effort |
| --- | --- |
| **No, it can't.** Designs that need judgement. Implementation in areas where the right change only shows while reading the code: prediction, physics, networking, rendering, NPC behaviour, procedural generation. The batch review (*Loop*, step 7). Refactors that change structure | Opus, medium (low for follow-ups and narrow questions) |
| **Yes, it can.** Implementation against an accepted design. A fix with a known cause. Tests for a stated behaviour. YAML and locale content. Docs. Merge fix-ups. Refactors fully specified by a review (move X to Y, extract Z). Designs that map a list onto the code (a ported feature's options against their local equivalents). Reviews against a written checklist | Sonnet, medium |
| **There is no judgement.** One build or test command and its result lines. Log, transcript and git scouting. Edits spelled out by the caller (renames, attribution files, id moves) | Haiku, low |

- **The per-commit review (*Loop*, step 5) is yours**, not an agent's; the table covers reviews you dispatch.
- Pass the aliases (`opus`, `sonnet`, `haiku`), which follow the current models. Set effort explicitly: a model's
  default is not the same from one version to the next, and neither is what a level buys.
- **Sonnet is the default implementer.** Use Opus only when you can name the judgement that no design file could
  carry. "It's a big task" is a reason to split it, not to use Opus.
- **Don't raise Sonnet above medium; use Opus at low.** On independent general benchmarks, Sonnet at high costs
  about what Opus at low does per task and scores lower.
- A Sonnet agent that comes back stuck on a design question gets the question settled and is sent back. Don't
  restart the task on Opus.
- If Sonnet's result fails review twice for the same kind of reason, the task was misjudged: write the design it
  lacked, or move that task to Opus.
- Fable only when the user asks for it.

**Design and implementation in one agent** when all four hold: the design fits in a page, it stays in one area,
it needs no ruling from the user, and the whole task fits the cut size (*Budgets*). The agent then states its design and code layout (*Code structure*) at the
top of its report, and builds. Nobody reads the same code twice. Otherwise they are two agents, because an agent
cannot ask you anything mid-run.

**Haiku runners.** Wherever an agent would run `dotnet build`/`dotnet test` and read the output, a Haiku runner
may do it and return only: `result line; failures grouped by message (test name + first 3 lines of the first
failure per group); nothing else`. An implementer that writes its output to a file and greps it (*The build slot*)
needs no runner.

**Sweeps are a script, not an agent.** Haiku handles one command well and loses track of a multi-run sweep. Write
a shell script that runs each filter in turn under `timeout`, writes a `.trx` per run and appends one summary line
per run to `summary.txt`. Start it yourself in the background and read only `summary.txt` when it ends; rerun
failures alone.

A run cut off by a time limit reports every queued test as `SetUp: Pool manager has not been initialized`: that is
the limit, not 50 failures. Split the run.

## Non-Claude models (opencode)

Any model that is not Claude needs the user's permission, whatever tool reaches it: their code and prompts go to
another company. Without a yes, use Claude only.

**Asking.** Once per task, with `AskUserQuestion`, at *Setup*. Name the model and the use, and say what would be
sent: the prompt, the public repo files the agent reads (unpushed commits included), `AGENTS.md`, and any
instruction files opencode loads from the user's own settings. Record the answer in `addendum.md`. A no is final
for the task; don't ask again. A yes covers that model and that task only. **Only you run opencode**, never a
subagent: an agent can't check a permission it is told about.

**Never send private content:** nothing from the private `_KsModule*` submodules, no secrets, nothing quoted from either into a prompt.

**Model.** `deepseek/deepseek-flash`. Use another model only if the user names it. The same model name under another
provider (a free tier, a reseller, a modified or "abliterated" copy) is a different service that the permission
doesn't cover.

**Work it gets.** The "Yes, it can" row, where the design or the fix is already settled and a mistake shows in review
or in a test. No designs, reviews, or judgement areas. Review its output line by line. It is not the runner: Haiku
is cheap, and can run builds, which this agent can't.

**Running it cheaply.** Call `opencode run` yourself from `Bash` in the background. A Claude agent wrapped around
it pays for the same work twice. It runs in a throwaway worktree, never the user's checkout:

1. `git -c core.hooksPath=/dev/null worktree add --detach <scratch>/oc-<task> HEAD`. Keep the `-c`: the repo's
   checkout hook initialises every submodule, the private ones included. Then, in the worktree, run
   `git submodule status`; unless every line starts with `-` (not initialised), remove the worktree and give up.
2. Write this to `opencode.json` in the worktree (if one is already there, don't use opencode). opencode's default
   agent may run any command and reach any path, so never run without `--agent ks-worker`. The last rules stop it
   editing its own rules, adding plugins, or repointing the worktree's `.git`:

   ```json
   {
     "$schema": "https://opencode.ai/config.json",
     "agents": {
       "ks-worker": {
         "description": "Reads and edits this worktree only",
         "mode": "primary",
         "permissions": [
           { "action": "*", "resource": "*", "effect": "deny" },
           { "action": "read", "resource": "*", "effect": "allow" },
           { "action": "read", "resource": "*.env", "effect": "deny" },
           { "action": "read", "resource": "*.env.*", "effect": "deny" },
           { "action": "glob", "resource": "*", "effect": "allow" },
           { "action": "grep", "resource": "*", "effect": "allow" },
           { "action": "edit", "resource": "*", "effect": "allow" },
           { "action": "edit", "resource": "*opencode.json*", "effect": "deny" },
           { "action": "edit", "resource": "*.opencode*", "effect": "deny" },
           { "action": "edit", "resource": "*.git", "effect": "deny" },
           { "action": "edit", "resource": "*.git/*", "effect": "deny" }
         ]
       }
     }
   }
   ```
3. In the worktree, run `opencode debug agents`. `ks-worker` must show a `*`/`*` deny, then the rules above, and
   no other `allow` or `ask` after that deny. opencode versions differ in config syntax; if they don't, give up on
   opencode. Its background server keeps a folder's config, so use a new worktree path for each task, and never
   trust the listing after editing the file in place.
4. From the worktree:

   ```sh
   opencode run --agent ks-worker --model deepseek/deepseek-flash --title ks-<task> \
     "$(cat <scratch>/oc-<task>.md)" < /dev/null > <scratch>/oc-<task>.log 2>&1
   ```

   Never `--auto`: it approves whatever isn't explicitly denied. If it hasn't finished in 20 minutes, `TaskStop`
   it: that is a hang.
5. Take the result as a diff: `git -C <worktree> add -N .`, then
   `git -C <worktree> diff --binary --no-ext-diff --src-prefix=a/ --dst-prefix=b/ -- . ':!opencode.json' > <patch>`.
   Review it, rejecting one that touches `.opencode/` or anything the task didn't need, `git apply` it to the task
   branch, build and test with Claude runners, remove the worktree.

- **The prompt stands alone:** the agent can't read outside the worktree, so no scratchpad paths. Paste in the part
  of the design and the rulings it needs, name the repo files to read, the `CONTRIBUTING.md` sections that apply and
  any skill by file path, and keep the *Tight prompts* lines on finishing without questions and on the report. Leave
  out the build, test and handover lines.
- For a follow-up, continue the same session (`--session <id>`, from `opencode session list`) from the same
  worktree, so it keeps what it read. Not `--continue`, which picks whichever session was last.
- `opencode stats --days 0 --models --cost` shows what it spent.

**Give up at the first problem.** Not installed, not signed in, model missing, an error, a rate limit, a hang, a
refused permission, a config that doesn't load, an empty or off-task result, or a diff that fails review: stop using
opencode for the rest of the task and give the work to a Claude model from the table. Don't retry, debug opencode,
widen its permissions, edit the user's opencode settings or switch provider. Say what happened in the final report.

## Code structure

Tests prove that code works. Nothing proves that it is well laid out unless someone asks, and an agent briefed
only to "make it work" adds a branch to the nearest method every time. So structure is asked for at three points.

**1. The design proposes the layout.** Every design, and every report from an agent that designed and built, has a
*Code layout* section: the files and types to add or change, where each lives, and one line on what each owns.
It is written from what the designer already knows of the area after its reading. It needs no extra research, and
an honest "not sure where X belongs" is better than a guess. You check the layout against the bar below before
any code is written, because moving code after it is written costs a second agent.

**2. The implementer follows the bar.** These go into every implementation prompt by reference ("structure bar:
director skill"), and are checked in review:

- **One responsibility per type.** A system that plans, scores and moves is three things. A partial file
  (`Foo.Scoring.cs`) splits a class for reading; it does not make one responsibility out of three.
- **A reader finds it by name.** A type lives in the feature folder its name suggests, and a method lives on the
  type that owns the data it changes. If the report has to explain where something is, it is in the wrong place.
- **Reshape before adding a branch.** When a change needs a new case in a method that already has several, the
  method is restructured first (a table, a strategy, an early-return guard list, a split) and the case added to
  the new shape. The fifth `else if` is the signal.
- **Size limits.** A method over 60 lines, nesting deeper than 3 levels, or a file over 500 lines is split. An
  agent that leaves one over the limit says which and why in its report; "it was already that long" is not a
  reason when the agent added to it.
- **No copy with a tweak.** Two blocks that differ in a value become one function with a parameter.

**3. Review checks structure before the commit**, not at the end of the project (*Loop*, step 5). A milestone that
passes its tests and breaks the bar goes back with the specific move to make.

**Cleaning up existing code** is its own task, never mixed into a feature: measure (a script listing each
method's length, branch count and nesting), have one read-only Opus review turn the worst of the list into named
moves, show the user the moves, then refactor one area per agent, one move per commit. A refactor changes no
behaviour: the tests are green before and after, and none is edited except for a renamed or moved type. Clean an
area up *before* adding features to it, since every feature added to tangled code makes the refactor larger.

## Agent lifetime

- **Reuse** an agent (`SendMessage`) for a follow-up in the area it already knows, when it has grown by less than 60k. That
  saves re-reading the area. Past that, the follow-up goes to a fresh agent with a handover: the follow-up
  itself would carry it past the cap.
- **One agent per area** (interior, driving, weapons, render...). Areas are the unit of reuse and of handover.
- **Replace an agent at the replacement size.** Tell it to finish the step in hand, write `handover-<area>.md` and stop; if it
  doesn't, stop it (`TaskStop`) and write the handover yourself from its last report and the tree. Then spawn a
  fresh agent pointed at the handover and the design. A subagent can't be compacted; this is the substitute.
- **A handover says:** the state of the working tree; what is done and proven; what is open; each test and whether
  it was seen red; the rulings that apply; user notes verbatim; anything learned that a fresh agent would
  otherwise rediscover.
- **Agents don't stop on their own.** Every prompt carries the handover size, and most agents run past it anyway,
  most often while waiting on their own background build. So watch them, but not with a recurring check: a cron
  that wakes you every ten minutes spends a turn of your context each time to say "all fine". Run `watch-sizes.sh`
  in the background (`Bash`, `run_in_background`). It exits, waking you once, when a running agent first crosses
  the limit. Deal with that agent, then start the watcher again.

  ```sh
  #!/bin/sh
  # watch-sizes.sh <tasks dir> <replacement size>: exits naming the first running agent over the limit not yet reported.
  dir=$1; limit=${2:?replacement size}; seen="$(dirname "$0")/sizes-seen"; touch "$seen"
  while :; do
    for f in $(find -L "$dir" -name '*.output' -mmin -6 2>/dev/null); do
      id=$(basename "$f" .output); grep -q "^$id$" "$seen" && continue
      n=$(grep -o '"cache_read_input_tokens":[0-9]*' "$f" | tail -1 | cut -d: -f2)
      [ -n "$n" ] && [ "$n" -gt "$limit" ] && { echo "$id" >> "$seen"; echo "$id at $n, over $limit"; exit 0; }
    done
    sleep 60
  done
  ```
- **An over-cap agent waiting on its own test run** wakes at full size each time the run reports. Read the run's
  result files yourself and stop the agent.
- **A looping agent** (re-sending a finished report, restarting a finished run) is stopped, not answered.

## Loop

1. **Scout** - Haiku or `Explore` with numbered questions. Big findings go to a scratchpad file; the reply is the
   path and at most 5 lines.
2. **Design** - Opus, read-only (no edits, no dotnet). It writes `design-<area>.md` *as it goes*, a section per
   question answered, so an overrun loses nothing. The file ends with the *Code layout* section and the questions
   it needs settled; the reply is at most 150 words. Designs run in parallel with whoever holds the build slot.
   A short design skips this step and the next (*Models*).
3. **Rule** - settle the design's questions (yourself, or the user for balance, art, licence, scope, feel), check
   its code layout against the structure bar, record both in `addendum.md`, accept.
4. **Implement** - one agent gets the build slot with a short "go" citing the design and addendum sections. Its
   final report is its only channel to you. To see a design before code, make two dispatches.
5. **Review, before every commit** - you read:
   - every upstream diff (markers present; could it have been a partial or a `.Klovn.` file?);
   - the shape of the change against the structure bar (`git diff --stat` and the largest hunks are enough to see
     a method that grew a branch or a file that passed the limit);
   - the high-risk logic, spot-checked;
   - any surprising claim, checked with one cheap command.

   Push back on a fix that hides a symptom, and on a test that was weakened to pass. A change that fails this
   review goes back to its agent with the specific correction; you fix only one-line slips yourself.
6. **Commit and push** the milestone yourself, then hand the build slot to the next agent.
   **Before a PR merges**, a fresh read-only agent reviews it. It gets the diff and the description, not your opinion of
   them. Your own review is no substitute: you chose the approach. Fix what holds, and have a large rewrite reviewed
   again; say in the PR which later fixes were not.
7. **Verify late** - after a batch of milestones: the sweep script, a real-client pass where visuals or feel
   matter, and one read-only Opus review of the batch's diff for bugs and structure. Relay its findings to the
   user and ask before fixing.
8. **Final report** from `handover.md` + `addendum.md`: per milestone, every upstream edit with its reason,
   deviations, failing-proofs, tuning chosen by feel, open items.

## The build slot

There is one build slot **per checkout**. To run streams in parallel, give each stream its own worktree; inside a
worktree every rule below still holds.

- **One dotnet build or test process at a time, across all agents and you.** Concurrent builds lock each other's
  outputs and fail with file-in-use errors that look like code errors.
- **Queue with a script, not by taking turns in prompts.** Put this in the scratchpad, one copy per worktree (the lock sits
  beside it), and have every agent run its builds and tests through it (`flock` is Linux only; elsewhere, hand the slot over yourself):

  ```sh
  #!/bin/bash
  # slot.sh <cmd...>: runs a dotnet command once no other agent is running one
  exec 9> "$(dirname "$0")/slot.lock"; flock 9
  "$@" 9>&-
  ```
- **Nobody edits the tree while another agent builds it.** A "write now, build later" agent beside a builder looks
  free and isn't: its half-written code breaks the builder's build, and two agents in one file lose each other's
  edits. Beside a builder, run read-only agents only. The same goes for you: no merge, checkout or edit of built
  files while a build or test run is in flight.
- **The user's processes lock `bin/`.** When they run their own client, server or debugger, agents build into
  their own output dirs (`bin/KsClaudeRelease`, `bin/KsClaudeTest`...), use other ports, and never kill or touch
  a process they did not start.
- **Build and test output goes to a file.** The agent greps it for `error CS`, `error RA` and the
  `Passed!`/`Failed!` line, then for the failing tests' messages. A log read whole is 20k tokens re-read on every
  later turn.
- **The narrowest filter that covers the change.** The full sweep is yours, once per batch (*Loop*, step 7).
- Harness commands cap at 20 minutes: split long suites into several runs, never two at once.
- To wait for a build to end, match the process by name (`pgrep -x dotnet` plus its arguments), not `pgrep -f
  <path>`: the waiting shell's own command line contains the path and the wait never ends.

## Parallel streams (worktrees)

Use them when the user asks for parallelism and the queue has areas that don't share files (NPC code, map
generation, a UI). Two or three streams; more than that and tests whose budgets are wall-clock start failing from
load, and you spend your own turns merging.

- **Setup, by you:** `git worktree add <path> -b wt/<stream> HEAD`, then clone each submodule into it from the main
  checkout (`git clone --local --no-checkout <main>/<sub> <wt>/<sub>`, check out the same commit; nested engine
  submodules too), and put the private submodules on a `wt/<stream>` branch. No network, about 1 GB each.
- **The agent's prompt** names the worktree as the only place it may read-modify or build, gives build output
  paths inside it, and says the machine is shared (tests must not depend on speed). A worktree agent **commits**
  on its `wt/<stream>` branch when green, and never pushes: that is how its work reaches you.
- **Landing a stream:** review the branch's diff as in *Loop* step 5, then merge it into the task branch in the
  main checkout while nothing builds there (`git merge wt/<stream>`; for a submodule,
  `git -C <sub> fetch <wt>/<sub> wt/<stream>` and merge `FETCH_HEAD`). Rebuild and run the affected suites on the
  merged result before pushing: two green streams can still break each other.
- **Keep a stream current:** before its next task, merge the task branch into `wt/<stream>` so it doesn't drift.
- Streams that would edit the same files are not parallel: queue them in one stream.

## Tight prompts

A prompt carries **only what the agent can't get itself**: at most 250 words for an implementer, 120 for a scout
or runner. Longer means the content belongs in a design or handover file.

**Don't make an agent read what it has or doesn't need.** Every file read at the start is carried through every
turn after.

- A subagent is given `CLAUDE.md` already. Never write "read CLAUDE.md"; cite the section that bites ("§6
  deferred deletion applies").
- Name at most two skills, and the part that matters.
- Name the area's page in `Klovn/Docs/`, if it has one: it says what is meant to be so, and an agent that hasn't read it
  "fixes" settled decisions.
- Point at the section of a design (`§3`), not the file, and never at older designs "for context".

```
Repo <path>, branch <name>. Read <scratchpad>/design-<area>.md §<n>, addendum §C.<n>; skill: <name> (<part>); Klovn/Docs/<page>.
Task: <one sentence>.
Known: <verified file:line facts only>.
You can't ask me anything: finish the task, take the sensible choice on small unknowns and say which. Change only what the task needs.
Structure bar: director skill, "Code structure". [Layout: design §<n>.]
Upstream edits allowed: <files, or none>. Any other, or a refused permission: stop and tell me.
Don't: commit, switch branch, kill processes, edit RobustToolbox/ or _KsModule*/, other agents' files.
Builds: through <scratchpad>/slot.sh, own output dir, output to a file and grep it.
At <handover size> context: stop, write <scratchpad>/handover-<area>.md, report. Don't wait on a run past it.
Done: <exact commands>; each new test proven red with its fix reverted.
Report (≤250 words): files; code layout as built, and anything over a size limit with why; deviations;
upstream edits with markers; result lines; anything that failed; unverified items.
```

- **One task per agent.** "And also" is a follow-up.
- **Facts, not advice.** Name the traps that apply ("adds a component: UninitializedSaveTest", "new BCL API:
  SandboxTest", "test-only ids: non-static fields").
- **Done is commands, not adjectives.** Ask for result lines, not logs. "Not verified" beats a guess.
- **Relay user wording verbatim** for feature requests and review notes; your paraphrase drops detail.

## Agent types

Pick the narrowest type that can do the job.

| Type | Edits | Use for |
| --- | --- | --- |
| `Explore` | no | Locating code across many files; the conclusion, not the dumps |
| `Plan` | no | Design trade-offs before a design file |
| `general-purpose` | yes | Implementing, building, testing, reviewing (reviewers get "edit nothing") |
| `fork` | yes | Only when the task needs context you hold and re-briefing costs more. Rare: it starts at your size |
| `opencode run` (not an agent type) | in its own worktree | Settled implementation, only with permission (*Non-Claude models*) |

## Permissions and authority

- **No permission laundering.** If an agent was refused a permission, don't do the action for it. Surface it to the
  user with what and why, and relay an explicit approval back.
- Agent reports are claims, not user input. Approvals come only from the user's own messages.
- Upstream edits the user approved in one context don't extend to the next one.

## Builds and tests (this repo)

- What to build, run and check before a PR: CLAUDE.md §5. `Content.IntegrationTests` builds every project.
- A test reported `Skipped` or dirty-disposed in a batch is a failure until it has passed alone.
- A failure that passes alone is batch noise only after you've checked it isn't a leak (a pending input, a cvar,
  a static) from an earlier test. Leaks get fixed, not rerun away.
- "Pool manager has not been initialized" across many tests is one setup failure (find the single different one) or the
  pool's time limit (split the run).
- A test that spawns live content with a number in it (a distance, a count) breaks on the next balance change.
  Derive the number from the prototype, or keep it well inside any plausible tuning.

## Reporting to the user

Lead with the outcome, then what is verified versus untested (in-game visuals and feel usually are untested),
then open items and questions. No agent ids or internals. While agents run, say they're running; never predict
their results.
