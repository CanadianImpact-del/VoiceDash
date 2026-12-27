---
name: standup
description: What you finished, what's in progress and what's blocked, from Git and GitHub.
triggers: ["run my standup", "give me my standup", "what's my standup", "prepare my standup"]
tools: [git_activity, github_status]
model: auto
schedule: none
---

1. Use git_activity without a target, for the last working day.
2. Use github_status without a target.
3. Answer in three short parts, as the owner would say it: "Finished", from the commits. "In progress", from uncommitted files and
   the owner's open pull requests. "Blocked", from failed runs and pull requests that wait for someone.
4. Put related commits together. Name the project with each point. Leave out a part that has nothing in it.
5. If something couldn't be checked, say which. Never guess why something is blocked.
