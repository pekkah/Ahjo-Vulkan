---
name: progress-report
description: Post a progress report on a GitHub objective or its sub-issue so another agent can resume. Use at milestones, when blocked, and before stopping.
---

Comment on the issue, starting with `Progress report`. Say, briefly: done, decided (and why), blocked, next, and what is finished that the human has not tried.
Include where the work is: branch, last commit SHA, worktree path, PR number (`#n`, not "above"), and the exact checks you ran with their results.
On a public repository leave out local paths; `git worktree list` finds the worktree from the branch.
Also say which model and effort you used and roughly the tokens and time spent, in one line.
Post one before stopping for any reason, including running out of context.
