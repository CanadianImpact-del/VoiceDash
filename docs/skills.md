# Skills

A skill is a routine in a `SKILL.md` file: a phrase that starts it, the tools it may use, and steps in plain words. A model
carries out the steps, so a new routine needs no programming. Your own skills are in `%AppData%\VoiceDash\skills`, each in a
folder with the skill's name. The Skills page lists them all, and says what's wrong with one that can't be used.

## Built in

| Skill | Say | What it does |
| --- | --- | --- |
| Morning brief | "give me my brief", "what's today's brief" | What needs you first, your calendar, the weather, CBC's top headlines and your last working day, in under a minute. Put together without a model |
| Standup | "run my standup" | Finished, in progress and blocked, from Git and GitHub |
| Project status | "how is VoiceDash going" | The branch, uncommitted work, the last build and the next step you noted |
| Wrap-up | "wrap up my day" | Sums up the day and asks for one priority for tomorrow, which is in the next morning's brief if you keep it |
| Learn my week | "learn my week" | Asks you four short questions and drafts up to three skills for you to look at |

They only look things up, except that wrap-up and learn my week can offer a note, and learn my week a skill. Both need your click.

## Making one

Say "Dwayne, make a skill for getting ready for lunch". Claude writes a draft, VoiceDash shows all of it, and it's saved only when
you click Approve. Or write the file yourself, for example `%AppData%\VoiceDash\skills\lunch\SKILL.md`:

```markdown
---
name: lunch
description: Gets the PC ready for a lunch break.
triggers: ["time for lunch", "I'm going to lunch"]
tools: [ask_owner, media, timer, battery]
model: auto
schedule: none
---

1. Pause whatever is playing.
2. Check the battery. Mention it only when it's under 30 percent and not charging.
3. Ask how long the break is, and start a timer with that length called lunch.
4. Say in one sentence what you did, and wish them a good meal.
```

Then say "Dwayne, time for lunch". The first time, and again whenever the file has changed, VoiceDash shows the triggers, tools and
steps and waits for a click.

| Setting | What it is |
| --- | --- |
| `name` | Small letters, digits and hyphens. The same as the folder's name |
| `description` | One sentence, for the Skills page |
| `triggers` | 1 to 10 phrases of two words or more. `{words}` in one stands for whatever you say there: `"how is {words} going"` |
| `tools` | The tools it may use, and no others. See below |
| `model` | `local`, `claude`, or `auto`: the local model for short, simple skills, and Claude when it isn't loaded or can't do it |
| `schedule` | `none`, or when it runs by itself: `daily 07:00`, `weekdays 07:00`, `mon wed fri 18:30` |

The file can be 16 KB, with every setting on one line. A phrase that already is a command, or another skill's trigger, keeps its meaning,
and the Skills page says so.

Also: "what skills do you have", "run the lunch skill", "turn off the lunch skill", and "stop" while one is running.

## What a skill can and can't do

- It uses only the tools it lists, whatever its steps or the model say. Each use goes through the same rules as your own commands.
- It can't give itself more rights, start another skill, run a program or script, or type.
- After it has read something others wrote, such as a commit message, a page or a calendar entry, anything that acts needs a
  click that shows exactly what it is.
- When it runs by itself it can only look things up. If it wants to do more, VoiceDash tells you instead.
- One run takes at most 10 tool uses and 2 minutes, without the time it waits for you.
- In the Restricted profile only built-in skills run, and those your organization approved (see [policy.md](policy.md)).

What a skill finds goes to the model that carries it out. With `model: local`, nothing leaves the PC.

## Tools

Only for skills:

| Tool | What it does |
| --- | --- |
| `ask_owner` | Asks you one question out loud and uses the answer |
| `offer_skill` | Drafts another skill and shows it to you |
| `offer_website` | Shows what one-page website it would make. Only a click starts it |
| `offer_work` | Shows a bigger job for Claude Code, and the file it would copy. Only a click starts it |
| `offer_note` | Shows your last answer, or all of them, and asks whether to remember it. Only a click saves it |

| Tool | What it looks up |
| --- | --- |
| `git_activity` | Your own commits, the branch and uncommitted files in the project folders chosen in Settings |
| `github_status` | Failed workflow runs, open pull requests and reviews waiting for you, with the signed-in `gh` program |
| `calendar_today` | Today or tomorrow, from the private calendar link in Settings |
| `weather_today` | The weather in your city |
| `memory_search` | A few of your notes that fit some words, shown on screen when they're read |
| `history_summary` | Counts of what VoiceDash did, without words |

These only look. They tell a skill whether there was nothing, or whether they couldn't check, and what they give counts as written
by others.

Everything you can ask for by voice, by these names: `launch_app`, `close_app`, `search`, `open_website`, `navigate_tab`, `new_tab`, `close_tab`,
`switch_tab`, `scroll`, `find_in_page`, `site_search`, `focus_app`, `fullscreen`, `exit_fullscreen`, `maximize`, `minimize`,
`open_folder`, `store_search`, `spotify`, `media`, `volume`, `brightness`, `battery`, `lock_pc`, `timer`, `reminder`.
