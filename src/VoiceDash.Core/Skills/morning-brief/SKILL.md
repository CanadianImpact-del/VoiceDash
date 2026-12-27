---
name: morning-brief
description: Your day in under a minute, with what needs you first. VoiceDash builds it in code, so no model is used.
triggers: ["give me my brief", "give me my morning brief", "read me my brief", "what's my brief"]
tools: [github_status, memory_search, calendar_today, weather_today, git_activity]
model: local
schedule: none
---

1. Look up failed builds and pull requests that wait for the owner, reminders from memory for today, today's calendar, the
   weather, and the last working day's commits.
2. Say what needs doing first. Leave out what's empty, and say what couldn't be checked.
3. Keep it under 45 seconds. The rest, with links, is on the dashboard.
