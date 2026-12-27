---
name: wrap-up
description: Sums up your day and asks for one priority for tomorrow. It's remembered only after you say yes on screen.
triggers: ["wrap up my day", "let's wrap up", "wrap up the day", "end my day"]
tools: [git_activity, github_status, history_summary, ask_owner, offer_note]
model: auto
schedule: none
---

1. Use git_activity with "today", then github_status, then history_summary with "today".
2. Use ask_owner once. Begin with one or two sentences about what got done today and what is still open, then ask: "What's your one
   priority for tomorrow?"
3. If the owner names one, use offer_note with "Priority for tomorrow". If they don't, leave it.
4. Answer in one sentence: whether it was saved, and a good evening. If something couldn't be checked, say which.
