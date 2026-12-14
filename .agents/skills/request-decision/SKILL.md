---
name: request-decision
description: Ask the human for a consequential decision. Use when intent conflicts or is ambiguous, an accepted ADR or constraint needs reconsidering, a change is breaking, authority or budget is insufficient, or investigation has stopped being productive.
---

Difficulty alone is not a reason to ask.

File an issue labeled `decision` in the repository, as a sub-issue of the affected objective: the question in
the title; then why it matters, affected objectives, evidence, the reasonable alternatives with their
consequences and risks, your recommendation, what is blocked and what can continue. Add it to the Project.

If the human is in the session, ask there too and record the answer on the issue. Only the human's answer
closes it; a comment is theirs only from the owner, a member or a collaborator (`authorAssociation`). Record a lasting decision as an ADR. Continue unrelated work.
