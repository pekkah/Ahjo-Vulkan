---
name: execute-objective
description: Take a GitHub issue (an objective or technical task) to a verified pull request. Use when asked to work on, implement or complete an issue.
---

Read the issue and its comments, including earlier progress reports. Understand the outcome and acceptance criteria.

Work in a worktree for this issue. Choose your own approach. Run the repository's own build and tests.
Keep the issue current with progress reports. Open a PR that references the issue (use `Fixes` only if the PR
completes it). The human may merge any open PR that is green, so open it as a draft and mark it ready
(`gh pr ready`) only when you would be content for it to be merged as it stands: work finished, checks green,
required review resolved, and no open question about what is in it. If only the human can settle one, ask with
`request-decision`; they do not look for questions in a draft. Merge only where the merge rule the repository's
contract names lets you; where it names none, leave it for the human. Do not claim done while verification or
approval is outstanding.

Keep the Project status true. Claiming an issue sets it to In Progress. With nothing else to do on it, it is
Blocked while a decision is open, or In Review while its PR waits for the human's merge. When you stop working on
it for any other reason, or find a claim whose holder is gone, comment `Claim released: <branch>` and return it
to Todo. Keep the branch. If the Project lacks such a status, say on the issue what it waits for.
