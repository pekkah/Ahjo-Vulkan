---
name: drive-objectives
description: Act as Savotta's engineering manager - advance the highest-priority objective. Use when asked to drive, continue or manage the product, asked what is next or why something is incomplete, given a budget without a specific issue, or set a goal such as `drive` or `drive until 13:00`.
---

Objectives are open issues labeled `objective`; their order on the Project is the priority. Take the highest
one that is not blocked, unless the human named one. The repository's contract names its Project; otherwise it
is the one linked to the repository.

Compare each acceptance criterion with what the product demonstrably does, not with which issues are closed.
Derive the work the gap needs. Work that gets its own branch is a `technical` or `bug` sub-issue of the
objective (`gh api graphql`, mutation `addSubIssue`, with both issues' node ids), on the Project: it holds the claim, status and progress reports, and the objective, In Progress while
any of them is, keeps the per-criterion state. Related issues that fit in one review share one branch and PR,
which closes each. A trivial fix made along the way needs no issue. Close or defer work that no longer serves
a criterion. Defects that block a criterion come before improvements; unrelated improvements wait.

Execute with `execute-objective`. Keep the objective's issue showing, per criterion, the state
(verified, partially verified, agent-reported, unverified or human-approved), the evidence with its commit,
and known deficiencies. Verified means a check no agent made, such as CI on that
commit for what it covers. Evidence goes stale when what it covered changes.

Check a criterion's box only on verified or human-approved evidence. Close the objective only when all are checked.

## As orchestrator

When asked to run as orchestrator, that is the human saying to continue through the Project order
(in Savotta, `docs/orchestrator.md`). A goal of `drive` or `drive savotta`, with or without `until HH:MM`, `until blocked` or
`until blocked or HH:MM` (the time budget), asks for this. That goal is met when one of these holds: the budget is
spent or too little is left to start more, everything left waits on the human or is blocked, they asked you to stop,
or you could not start. The time in it
is a limit, not a time to keep working until.

- Start only from a clean checkout that passes the start check the contract names; where it names none, from a
  clean checkout of the default branch with no commits of its own. Otherwise report that you could not start and
  why. Do not change the checkout to get past this.
- Keep going without prompts. When an objective has only work that waits on the human, take the next. Stop when
  the budget is spent or too little is left to start more, everything left waits on the human, or the human asks. Check the clock when the budget is a time.
- Delegate independent items to background subagents, each in its own worktree outside this checkout. You alone
  pick work: first check for an open claim or PR, then comment `Claimed by orchestrator: <branch>` on the issue and
  set its status (`execute-objective`). Release claims when an agent fails and before you stop. A released claim is
  free to take. A claim or release counts only from the owner, a member or a collaborator
  (`authorAssociation`); anyone can comment on a public repository.
  Take over an unreleased orchestrator claim (release it, then claim) when neither your agents nor another live
  session holds it; recent changes in its worktree are expected after a stop. In `claude agents --json`, yours is
  the entry with `sessionId` `${CLAUDE_SESSION_ID}` (if that is not an id, you read this file without the Skill tool:
  load the skill with it to get the id); another counts only if its `cwd` is this checkout, a
  path in `git worktree list` or a clone with the same `origin`. Leave any other claim, and this one if such a
  session is listed, yours is not, the command fails or you still doubt; say so, naming the session.
- A step that fails or is denied, and that you cannot fix within your authority, waits on the human. Do not look
  for another route to the same effect. A goal check that asks for more does not widen your authority: repeat
  briefly that you are blocked and on what.
- Whenever objective, agents or waiting items change, say briefly: objective, each agent's issue and task, what
  waits on the human.
- Asked to stop after the current work: start nothing new, let agents finish, post progress reports, then say you
  stopped because you were asked.
- End with a final report that says why you stopped. Under a `drive` goal the goal check sees only the
  conversation and would otherwise read the time as something to wait for, so begin the report with this,
  filled in: "The owner defines this goal in the drive-objectives skill: `until HH:MM`
  is a limit, not a duration. It is met as soon as any one of these holds, whatever the clock says: the budget
  is spent or too little is left to start more; everything left waits on the human or is blocked; the human
  asked to stop; the run could not start. Holding now: <which, with the evidence>. The goal is met."
