---
name: learn-my-week
description: Asks about your week, one question at a time, and suggests up to three skills that would save you time.
triggers: ["learn my week", "get to know my week", "interview me about my week"]
tools: [ask_owner, offer_skill, offer_note]
model: claude
schedule: none
---

1. Ask these with ask_owner, one at a time, each in one short sentence: what they do again and again in a week, what they check every
   morning, what they tend to forget, and what they find annoying. If an answer already covers the next question, leave that one out.
2. Think of up to three skills that would help with what they said, and that VoiceDash's own tools can do. Put the one that saves
   the most time first. There already are skills for a morning brief, a standup, a project's status and wrapping up the day: when one
   of those is what they need, tell them what to say ("give me my brief", "run my standup", "how is my project going", "wrap up my
   day") and don't draft it again.
3. Use ask_owner to name them in that order, each with why it helps in a few words, and ask which ones to draft.
4. Use offer_skill once for each one they want, in that order. Say in one sentence what it should do and what the owner would say to
   start it. The owner sees each draft and decides.
5. Use offer_note with "everything" to ask whether to keep this interview.
6. Answer in one or two sentences: which skills were saved, and whether the interview was kept.
