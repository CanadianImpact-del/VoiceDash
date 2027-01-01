# Privacy

What VoiceDash hears, keeps and sends. It has no accounts, no ads and no usage reports, and its makers receive nothing.

## The microphone

- Nothing is heard before you accept the notice at the first start. Typing works without it.
- After that VoiceDash listens for its wake word, so **it hears everyone in the room**. Tell them. You can turn the wake word
  off in Settings; then it only listens after Ctrl + Alt + Space or the talk button, or while it waits for your answer.
- Sound becomes words on your PC. It's never sent anywhere and never saved.
- For 8 seconds after a spoken answer (3 to 15 in Settings) it also takes a question without the wake word, with a countdown
  on screen. **Other people talking then can be taken for you, and what sounds like a question can go to Claude.** Anything
  that doesn't look like a question or a harmless command is dropped, unwritten. Off in the Restricted profile, while another
  app uses the microphone, and whenever you turn it off in Settings.
- A phrase that isn't for VoiceDash is dropped after it was turned into words. With the wake word off it isn't even turned
  into words.
- A MIC ON sign and a red dot on the tray icon show when it's listening. While it's muted, Windows can still show the
  microphone as in use: VoiceDash keeps it open and throws the sound away.

## What goes out

The line above the dashboard's panels says what left the PC for the last request.

| To | What | When |
| --- | --- | --- |
| Anthropic (Claude) | Your question or request, the earlier ones of that conversation, and the names of your dashboard's apps | You say something that isn't a known command, and Claude is on |
| Anthropic (Claude) | The text, title and address of a web page, without the part after `?` or `#` | You ask about the page; VoiceDash shows which site it's sending |
| Anthropic (Claude) | What you asked for | You ask for a website |
| GitHub | A request for the design helper's files, once | You plan a website |
| Anthropic (Claude) | A skill's steps, what you said, what you answer, and what its tools find: commit subjects, file names, calendar entries, GitHub titles, the weather | You run a skill that Claude carries out. With `model: local` nothing goes to Claude |
| Anthropic (Claude) | Up to four of your own notes that fit your question, at most 1,200 characters, shown on screen each time. Up to 20 notes when you ask it to tidy them without the local model | You ask Claude something your notes help with. Never when "Keep memory on this PC" is on, or for a question without the wake word right after an answer |
| The website itself | A normal request for that page, without your sign-in | You ask about the page, or open a result or a story on the dashboard |
| Open-Meteo | A city name | You ask about the weather, or a skill or the morning brief does |
| CBC | A normal request for its public list of headlines, without anything about you. When you asked for them, also for their pictures | You ask what's in the news, or the morning brief is made and "Include the top news headlines" is on |
| Your calendar's provider | A request for your private calendar link | A skill or the morning brief uses your calendar, at most every 10 minutes |
| GitHub, through your own `gh` | Requests for runs, pull requests and reviews | A skill or the morning brief uses GitHub |
| You.com | Your search words, or what you copied | You ask for a search or for news about something, or a model searches for you. The results come up on the dashboard. You.com may use the words to improve its service |
| Openverse | Your search words, and a request for each picture that's shown | You ask for pictures. They come from Openverse's own copies, so the sites they're from don't hear of it |
| The site you name, DuckDuckGo, or the Microsoft Store | Your search words, or what you copied | You name a site, a browser or a search engine, showing results on the dashboard is off in Settings, or the search service has no answer. It opens in your browser, or in the Store |
| Hugging Face, GitHub, PyPI | A download request | A speech model, voice or program is needed for the first time |
| GitHub | A request for the list of releases, and the download | You ask an installed copy to update or go back. It never checks by itself |

Each of these sees your internet address, as any website does. What Anthropic does with your questions depends on how you
reach it: with your own Claude account through Claude Code, or with an API key. Its own privacy terms apply.

**What's taken out first.** Things that look like passwords, keys and card numbers are removed from pages and answers, and a
question, or a search for the dashboard, that holds one isn't sent. It works by patterns, so an unusual secret can be missed: don't
ask about pages that show one. You can list sites whose pages are never read, and pages on your own network are refused unless you allow them.

**What a search finds**, the news and the pages you open on the dashboard are only shown. No model gets to see them, and they're only
kept in memory until you close them or search again.

**The local model** and the copy of Wikipedia, if you set them up, run on your PC and send nothing.

## What stays on your PC

In `%AppData%\VoiceDash`:

| File | What's in it | How long |
| --- | --- | --- |
| `history.db` | Encrypted. What kind of thing VoiceDash did, when, how long it took and whether you approved it. Not your words, what it typed, or what a page said | 90 days, or what you set in Settings |
| `history.db`, timers and reminders | Encrypted. Their names, texts and times | Until they go off or you cancel them |
| `history.key` | The key of `history.db`, itself encrypted for your Windows account | As long as `history.db` |
| `voice.log` | When VoiceDash started and ended, when the microphone worked and when not, and when it heard something: how long that was, and whether it was for VoiceDash, a command without its name, or neither. Not which microphone. Your words only if you turn that on | Starts again at 1 MB |
| `errors.log` | Errors, with secrets, page addresses and quoted words removed | Until you delete it |
| `feature-requests.md`, `claude-code-request.md` | Features you asked it to build, in the words of the request | Until you delete them |
| `settings.json`, `apps.json`, `token-usage.json` | Your settings, apps, and how much Claude was used | Until you delete them |
| `settings-backups` | The last five versions of your settings, to bring back what an older VoiceDash leaves out or a damaged file loses | Until you delete them |
| `claude.key` | Your API key, encrypted for your Windows account | Until you remove it in Settings |
| `calendar.key` | Your private calendar link, encrypted for your Windows account. The calendar itself is only kept in memory | Until you remove it in Settings |
| `outputs` in your memory folder | The morning brief and what scheduled skills found, as files. Not encrypted. A brief can have titles from your calendar and GitHub in it. No model gets the brief | Until you delete them |
| `history.db`, if you turn on History | Encrypted. What you asked out loud with the wake word or right after an answer, the answer, the time and which model it was. Never sound, what you type, questions about pages, skills with your calendar, answers that used your notes, or anything that looks like a secret. The switch "Don't save this conversation" pauses it | 30 days, or 1 to 365. Deleted words are overwritten, also in the search index |
| `memory` | What you asked it to remember, as plain files. **Not encrypted**, so they can be opened in Obsidian; a folder in OneDrive is copied there. An index is in `history.db` | Until you say "forget" and click, or delete them. OneDrive and backups can still have copies |
| `VoiceDash websites` and `VoiceDash work`, not in this folder: on your D drive, or else in your user folder | The websites and the other work you had made, as plain files | Until you delete them. "Delete my data" leaves them |
| `skills` | The skills you made | Until you delete them |
| `piper`, `piper-py`, `voices`, `models`, `speech` | Downloaded programs, voices and speech models | Until you delete them |

### What the encryption is good for

`history.db` is encrypted as a whole, including its search index and the files SQLite puts beside it while writing. That
protects a stolen disk, a copied file, and the file from other ordinary users of the PC. **It doesn't protect against a
program that runs as you**: it can ask Windows for the key just as VoiceDash does. If the key is lost, so is the history;
VoiceDash then says so, keeps the files and stores nothing until you choose to start a new one in Settings.

Everything else in the table is ordinary files. BitLocker or Windows device encryption protects those on a stolen disk;
Settings says whether it's on, if Windows tells. VoiceDash never turns it on or changes it. A deleted file isn't always gone
from an SSD: the drive decides when it really erases. That's also true of the unencrypted history of earlier versions, which
VoiceDash deletes after moving it.

### Conversations with Claude

A conversation is only in the memory of one running Claude Code, started with saving turned off. It ends when you say "new
conversation", when VoiceDash closes, or after 30 minutes without a question. Questions about web pages each get a Claude Code
of their own.

Two things are saved, in Claude Code's own folder under `%UserProfile%\.claude`, readable:

- Conversations from before this version. Settings › Privacy offers to delete them and shows the folder first.
- Coding sessions you start by having VoiceDash build a feature, so that the work can be resumed.

## Deleting it

Settings › Privacy › **Delete my data** removes the history, the questions and answers it kept, the notes, briefs
and results it wrote in your memory folder, the logs, the feature requests, the token counts and the conversations VoiceDash once
had Claude Code save. Files you wrote in the memory folder yourself stay, and so do
timers and reminders. Your settings, apps, key and the downloads stay. To remove everything, uninstall VoiceDash and
delete `%AppData%\VoiceDash`: uninstalling leaves that folder.

What was already sent to Anthropic isn't deleted by this. That's done with Anthropic.
