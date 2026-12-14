---
name: change-direction
description: Handle a spike, detour or switch of direction, and carry a change of intent through everything that depends on it. Use when the human changes or drops an objective, accepted decision, experience specification or constraint, or wants to try another approach.
---

First settle which it is; ask if unclear.

- **Spike:** a question to answer before deciding whether to change. State the question, the limit (time or
  spend) and what would answer it. Accepted records and objectives stay, the other work goes on, and the
  spike's code is not merged. Report what was learned; the human decides whether a detour or switch follows.
- **Detour:** another direction for now. The old one is kept as the fallback; say what brings it back.
- **Switch:** the old direction is dropped.

Making a detour permanent, or returning from it, is a change of its own and goes the same way.

## Detour or switch

It can start at any of the things above and reach the others. Before editing anything, show the human what it
affects and what it costs, and wait for their confirmation:

- What was said to change, in their words.
- Records, specifications and objectives that serve or rely on it: search them, do not rely on memory.
- Open decision requests, pull requests, worktrees and claims.
- What is already built on it: kept, reworked or dropped.

Then:

- Records and specifications: supersede, never rewrite, all in one pull request for the human to merge. The
  old ones apply until then.
- Objectives: propose the new text; only the human changes outcomes and criteria. A changed criterion is
  unchecked, since its evidence no longer proves it.
- Decision requests that no longer matter: say so on them; only the human closes them.
- Your own pull requests and claims: park or close them with a note. Tell others about theirs.
- The technical backlog is yours to re-plan.

A new record or specification says what it `Serves` (objective), what it `Relies on` (records) and, where
reversing it is expensive, when to `Reopen`. Try such a choice with a spike before building on it.
