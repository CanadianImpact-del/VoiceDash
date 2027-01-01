# Changelog

What changed for people who use VoiceDash. The version is the Git tag, for example `v1.0.0`. Each release needs a heading
here, `## 1.0.0 - 2027-01-15`: the release workflow uses the text under it as the release notes.

## Unreleased

### Added

- An installer. Installed copies update from the published releases, and "go back to the previous version" undoes it.
- A privacy notice before the first listening, and a MIC ON sign and a red dot on the tray icon while the microphone is live.
- Settings for what VoiceDash may do: a Restricted profile, blocked sites, Windows Hello for approvals, how long the history
  is kept, and "Delete my data".
- Machine policy for organizations, with ADMX templates. See `docs/policy.md`.
- After a spoken answer you can ask a follow-up without the wake word for a few seconds. Only questions, pausing, turning the
  volume down and muting work then. The notice at the first start explains it, so it's shown again.
- Clicking links, buttons and videos on web pages: "click Sign in", "click the first video". Buttons that buy, send, delete,
  install or allow something need a click on Approve. Off in the Restricted profile.
- Searches on the dashboard: "search for pancake recipes" and "show me pictures of cars" put what's found on numbered cards, without a browser and without Claude. "Show the second one", "next picture", "close the results". A page you open is there to read, or opens in the browser when it can't be shown that way. Say "in Edge" or "google ..." for the browser, which also opens when the search service has no answer. Settings can turn it off.
- "What's in the news" shows CBC's top stories with their pictures and reads out the first three, and "any news about the ferry" searches for it. Claude isn't asked for that any more.
- Timers and reminders, volume, any media player, screen brightness, battery level and locking the PC.
- Early reminders: for anything two or more days away, VoiceDash asks when to remind you beforehand, and reminds you then and at the time itself. It also understands "a week from now" and "January 8".
- Four panels on the dashboard, each of which can be hidden: today's brief, timers and reminders, skills, and memory. A line above them says what's running, which model handled the last request, and what left the PC for it.
- Built-in skills: standup, project status, wrap-up, and learn my week, which asks about your week and suggests skills.
- Morning brief, if you turn it on: ready at the time and on the days you choose, put together without a model, and read only when you say so. It has your calendar, reminders, the weather and CBC's top headlines, which Settings can turn off. "What's today's brief" reads it at any time. Skills with a `schedule` now run by themselves, and may then only look things up.
- History: questions you ask out loud and their answers, if you turn it on. The same question gets the earlier answer when it can't have changed.
- Memory: notes you ask it to remember, in plain Markdown files that also open in Obsidian. A model can never save one.
- "Make a website about my bakery", or talk it through first and say "build me a sample": Claude writes one page, which is saved in a new folder under `VoiceDash websites`, on the D drive or else in your user folder, and opened. It can't load or send anything.
- "Plan a website for my bakery": Claude Code interviews you, with a template for the design, security and tests, before any code is written.
- "Work on my sales spreadsheet" or "explain this in depth": Claude Code does the job on a copy, in a folder of its own, and VoiceDash opens the result.
- A calmer dashboard: one place to talk, the conversation as high as the window so a question's Approve button is always in sight, near-white text, green only for what's live or the main button, and red for the microphone and Emergency stop. It stands still if Windows is set to show less animation.
- The local model no longer tells the same joke every time: jokes, stories and complaints about the last answer go to Claude, which hears what that answer was.
- Settings can't get lost quietly: the last five are kept, a damaged file is replaced by the last good one, and what an older copy of VoiceDash leaves out comes back. VoiceDash says so when that happens.
- "Stop repeating yourself" is no longer taken for an app to close, "not this song" goes to the next one, and "open Notepad and after that ..." does both.
- "Update yourself" also runs the app's own tests on the new version, and puts the previous one back if they fail. It takes about three minutes.
- Skills: routines in a text file, or made by voice, that may only use the tools they list. See `docs/skills.md`.
- Skills can look at your Git projects, GitHub, your calendar, the weather, and counts of what VoiceDash did.
- Much more natural voices, made entirely on this PC: Pocket TTS and Kokoro. Settings has a page that plays the same replies in
  three voices without saying which is which. Your voice stays what it is until you pick another. If a voice can't keep up,
  VoiceDash goes back to Piper or Windows and says so once.
- Times, dates, prices, units and versions are read out the way people say them, and you can list names a voice gets wrong.
- VoiceDash says once when the microphone is muted, turned down or very quiet. It never changes it.
- A history of what VoiceDash did, without your words, in `history.db`. It replaces `routing.log`. The file is encrypted, and
  one from an earlier version is moved across.

### Changed

- Claude Code no longer saves what you say to VoiceDash. One Claude Code runs per conversation, and answers are spoken as they
  come in. Settings can delete the conversations saved before.
- VoiceDash runs on .NET 10. Building it from source needs the .NET 10 SDK.
- Some things now need a click on Approve, because anyone near the microphone could say them: pressing Enter outside a
  browser, approving code, building features and updating.
- What you allow is good for that one thing, once, and for a minute; longer only for what takes longer, such as an answer from
  Claude. If VoiceDash was stuck for a while, it says so and leaves it, instead of doing it when you're already somewhere else.
- In the Restricted profile, an organization's list of approved commands now also decides whether anyone may ask about the
  weather, which sends the name of a city, and whether skills may use Claude.
- VoiceDash doesn't type into terminals, password boxes or windows that run as administrator.
- With the wake word off, nothing you say is turned into words until you press the hotkey or VoiceDash asks you something.
- The words it hears are no longer written to `voice.log`, unless you turn that on. Old logs are cleaned once.
- Things that look like passwords, keys and card numbers are taken out before anything goes to Claude. A question that holds
  one isn't sent.
- Page questions can't act on your PC, aren't kept in the conversation, don't go through a proxy, and refuse pages on your
  own network unless you allow them.
- Every download is checked against a known hash. The Mike voice needs Python 3.11 or newer and is set up again once.
- The dashboard keeps the latest 300 lines. It used to keep all of them until you closed it, and took more memory with each.
- A question right after an answer, without the wake word, no longer takes along notes from memory: anybody in the room may
  have asked it.
- When a step of a sentence isn't allowed, the steps after it aren't done either. In the Restricted profile, "go to
  example.com and scroll down" used to scroll the page that was open before, if the site wasn't approved.
- After Emergency stop, the result of a bigger job that was under way isn't opened by itself. VoiceDash says where it is.
- What Claude or a skill does on a page it only just opened waits until the page is there, as your own commands did already.
- "Close this tab in Edge" closes the tab. It used to ask Claude about the page.
- In the Restricted profile, "go to Wikipedia in this tab" opens a new tab if Wikipedia is approved. It used to be refused,
  because VoiceDash may not type the address there.
- `voice.log` now has dates, when VoiceDash started and ended, when the microphone worked and when not, and whether something it ignored
  was a command without its name. It never says which microphone, and has your words only if you turn that on.

### Fixed

- On a PC without a fast graphics card, a phrase could take half a minute and longer, because VoiceDash used its large speech model
  all the same. It now tries how fast the PC is. Where it's too slow for that model, the quicker one takes one to two seconds.
- Emergency stop right after you approved it also keeps a new skill, tidied notes and a forgotten note from being written.
- Web pages and websites can't freeze the window any more, however large, slow or odd they are.
- A note is found with or without its accents: "muller" finds "Müller".
- The history no longer loses what a skill did by itself while nobody had said anything yet, and it knows which request started
  an update or the building of a feature.
- Emergency stop ends what was still to come, at whatever moment you press it: typing, clicks, questions to Claude and what
  Claude was about to do, answers and the morning brief while they're being looked up, skills, and websites, jobs and updates
  that are being prepared. Words on screen that haven't been sent yet are dropped too. Much of this used to go on. A headset
  that was unplugged just before no longer gets in its way. Timers, reminders and Claude Code windows that are already open
  stay.
- After a stop, or when a site takes too long, VoiceDash no longer connects to that site after all. It asked for nothing there,
  but the connection stayed open for a while.
- When your headset or speakers go away in the middle of an answer, VoiceDash notices at once. It used to think that it was
  still speaking, and heard nothing until you pressed Emergency stop or the hotkey. With nothing to play sound on it says so
  once, and speaks again when there is.
- A microphone that was unplugged no longer needs a restart: VoiceDash hears you again as soon as it's back, and goes along
  when you choose another one in Windows. Until then the MIC ON sign is off and the screen says that there's no microphone.
  The sign used to stay on, and the screen said "Listening" again after the next answer.
- The screen no longer says "Listening" while an answer from Claude is still being read out, or after a typed question while
  the microphone is muted. The MIC ON sign was right.
- The microphone button also changes when you mute from the tray menu or unmute with the hotkey. Resume is only there when it
  can turn the microphone back on.
- A natural voice no longer stays one sentence behind after it was stopped at an unlucky moment.
- When something unexpected goes wrong with a phrase, VoiceDash says so instead of staying silent.
- Text that takes too long to check for passwords and keys isn't sent or written down.
- The line above the dashboard's panels goes by what was really sent, and changes when something goes out later. It used to say
  that nothing left after "open YouTube" or "do you support ...", and that something did after a search that never opened or a
  page that couldn't be read.
- In the Restricted profile, "open YouTube" works when that site is approved, just as "go to YouTube" did.
- After "Delete my data", Claude isn't told any more about an earlier question that the history had answered.
- A skill file that another program had open is read again at the next request. It used to be left out until a file changed.
- The screen says "Asking Claude" only when it's Claude, and no longer goes back to "Listening" while a newer question is
  being answered.
- When a skill offers to have something built, Claude Code no longer gets an earlier question that has nothing to do with it.
- Asked for the weather without a city in Settings, VoiceDash only says that it searched the web when your browser opened it.
- A natural voice isn't given up after one hiccup: it's started again first. Pocket TTS no longer gets marks without words, which made it stall.
- VoiceDash starts on a PC without a sound device.
- Closing VoiceDash waits for the last things to be written, also when the PC is busy.
- Closing VoiceDash, or updating it, while it was turning speech into words could crash it. It now lets that finish first, for up to
  five seconds.
- No voice is downloaded while spoken replies are off.
- Started without loudspeakers or a headset, VoiceDash speaks once there is one. It used to stay silent until you restarted it.
- With Speak replies off, the screen no longer keeps saying "Heard: …" while a card waits for your click or your yes.
- The screen says "Getting ready to listen" until VoiceDash can hear you. It used to say "Listening" from the first moment, even
  while the speech model was being downloaded the first time, which can take minutes.
- When listening can't start, such as without internet the first time, VoiceDash keeps trying. It used to need a restart.
- When the privacy settings of Windows keep the microphone from VoiceDash, it says so and offers to open them, and it listens as
  soon as it may. It used to say that there was no microphone.
- The installer also installs Microsoft's Visual C++ runtime when Windows has none, or an old one. Without it VoiceDash started, but
  couldn't hear or speak with a natural voice. A VoiceDash that was built from source says what's missing and where to get it.
- After going back to a version that can't read what a newer one saved, VoiceDash says so: history and reminders are back after the next
  update. It used to say nothing, and reminders just didn't come.
