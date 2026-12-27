---
name: project-status
description: Where one project stands - its branch, uncommitted work, last build, and the next step you noted.
triggers: ["how is {words} going", "what's the status of {words}", "project status of {words}", "where was I with {words}"]
tools: [git_activity, github_status, memory_search]
model: auto
schedule: none
---

1. The owner's words name the project. Use git_activity with the project's name and "this week".
   If they named none, use "this week" alone, and take the project they worked on last.
2. Use github_status with the project's name.
3. Use memory_search with the project's name and "next step".
4. Say the branch, how many files aren't committed, how the last build ended, and the next step when a note names one. At most four
   sentences.
5. If no project has that name, say so. If something couldn't be checked, say which.
