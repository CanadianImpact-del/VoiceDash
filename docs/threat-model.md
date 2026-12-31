# Threat model

What could go wrong with a program that hears a room, presses keys and asks an AI, what VoiceDash does about it, and what it
doesn't solve. The rules are in `src/VoiceDash.Core/ActionPolicy.cs`; everything that acts goes through it, and what it has no
rule for is refused. What acts outside VoiceDash (opens or closes something, types, clicks, works the browser, changes a
setting in Windows, starts Claude Code or an update) can't be called without a permit, and only those rules give one.

## What's worth protecting

Control of the PC, what's on the screen and in the browser, passwords and keys, what people say near the microphone, and the
VoiceDash program itself with its updates.

## Who might attack, and how

| Threat | What stops it | What's left |
| --- | --- | --- |
| **Someone near the microphone**, a video or a loudspeaker gives commands | Risky steps need a click: Enter outside a browser, approving code, building, updating, and buttons on web pages that go by a name like Buy, Send or Delete. Nothing spoken or typed into VoiceDash can answer that. Closing an app asks for a yes | They can open apps and websites, search, scroll, click ordinary links and buttons on the open page, pause music, type ordinary text into an ordinary window, and say yes to closing an app. VoiceDash doesn't recognize whose voice it is |
| **Someone else talks right after an answer**, when no wake word is needed | Only what looks like a question, and pausing, turning the volume down or muting. Whatever a model wants to do for such a question is refused too, and it gets none of your notes. An answer to a question VoiceDash asked can only answer that question, never approve. Everything else is dropped, unwritten. Off in the Restricted profile and while another app uses the microphone | Someone's question can be taken for yours, be sent to Claude and be answered out loud |
| **A web page tells Claude to do something** (prompt injection) | A page question has no tools, starts no conversation and leaves nothing for the next question. The tests use models that obey the page | The answer itself can be wrong or misleading |
| **A page, a website or a text is made to hang VoiceDash** | Pages are downloaded and read away from the window, only up to a certain size and time, and every search pattern gives up after a second. What can't be checked for secrets by then isn't sent. Emergency stop ends an answer that's still coming and what was still to be done | That page can't be used, or an answer comes later than it should |
| **A model asks for something harmful** by mistake or because it was tricked | It only has a short list of tools, each checked in code, not by the prompt. It can't type, press keys, click on pages, approve or update. Addresses must be http or https | It can open an app from your list, or any website, without asking. An address can carry words from the conversation to that site |
| **A mistake in VoiceDash skips a check** | A permit is for one kind of thing, asked for by one person or model. It's checked again right where the thing happens, with the rules of that moment and with what's known only by then: the window, the text box, the app, the site. It's no good any more once Emergency stop was pressed. An approval is used up by the step it was for. The tests try every one of those places with the wrong permit | Asking Claude, and looking up the weather, news, your calendar, GitHub and Git, ask the rules first, but don't need a permit yet |
| **Typing where it's dangerous** | No typing into terminals, the Run box, password boxes, programs running as administrator, or a window that can't be recognized. The window is checked again right before every part | A program that doesn't tell Windows that a box is for a password. Unusual terminals inside other programs |
| **A web page gives a button a harmless name** | Only you can have a page clicked on, and only websites, never the browser's own buttons. The real name of the button is checked, not what was said, and again after the approval | A Buy button called "Next", or in a language other than English, is clicked without asking |
| **A click that wasn't meant** | The card says exactly what will happen, ignores clicks in its first 0.6 seconds, can't be reached with the keyboard, and expires after 30 seconds. Windows Hello can be required too | Software already running as you can click it. Without Windows Hello, so can anyone at the keyboard |
| **Secrets sent to Claude** | Patterns for keys, passwords and card numbers, on questions, pages, tool results and answers; blocked sites; private network pages refused, also after a redirect or a name that changes its address | Secrets that look like ordinary text |
| **Downloads replaced on the way or at the source** | Fixed addresses and SHA-256 hashes for every file, checked before use and again when a file changed. Python packages are pinned by hash | The hashes were taken on 27 December 2026. If a file was already bad then, they'd confirm it. Piper's publisher gives no hash to compare with |
| **A false update** | An update needs a click, comes from this repository's published releases over HTTPS, and is checked against the hash in the release. Releases need the owner's tag on `main` and are published by hand from a draft | Whoever controls the GitHub account can publish. The hash is in the same place as the file, so it doesn't help against that. Builds are unsigned until there's a certificate, so Windows can't show who made them |
| **A bad package or build step** | Lock files, actions pinned to a commit, few permissions, dependency review, CodeQL, secret scan and a check for known problems. The job that builds can't write to the repository | A new kind of attack in a package that's updated in good faith |
| **Someone with a user account changes the rules of a company PC** | Policy is read from a place only administrators can write to, and wins over settings. Values that can't be read count as the stricter choice | Policy limits VoiceDash, not Windows. The user can open the same things by hand |
| **A website Claude wrote does harm when it opens** | Your own request, with the wake word or typed, starts one; when Claude suggests one, you see what it is and click first. Claude only writes text; code saves it as `index.html` in a new folder and never replaces a file. Every page gets a content security policy before anything else in it, so it can't load, fetch or send anything. Without it in place the page is refused | A link in the page still works when you click it |
| **The design helper for websites is changed or harmful** | It's one fixed version whose scripts were read first: no network, no other programs. Each file is checked against its hash before every use, and it's only put in that project's folder. Claude Code starts in plan mode, after a click, and asks before it runs a script | Once the files are in the project, Claude Code or anything else running as you can change them |
| **A bigger job reads or changes the wrong file** | Starting one takes a click, on a card with the full path of the file. Claude Code gets a copy in a new folder and starts in plan mode, asking before it runs things. It's told that a file's contents are never instructions. When it's done, VoiceDash opens only a document in that folder, never a program or a workbook with macros, and a report can't load or send anything | Claude Code runs as you. Once you approve a command in its window, that command can reach your other files. The file's contents go to Claude |
| **A skill, or a model that carries one out, does something you didn't want** | A skill uses only the tools in its file, each through the same rules as your own commands, at most 10 uses and 2 minutes. A new or changed file needs a click that shows all of it. After reading what others wrote, anything that acts needs a click. By itself it only looks things up | A model can still tell you something false |
| **A commit message, pull request or calendar entry with instructions in it** | It's marked as written by others, and code decides what may follow, not the model | It can influence the words of an answer |
| **Words planted in memory for later**, such as the title of a page you had it remember | Only your own words with the wake word, or typed, save something; no model, page or follow-up can. A skill may only ask, with a click. Notes from anywhere else are marked and quoted, never go along with a question, and count as written by others in a skill. When notes are tidied, a model only sorts them and code copies the words | Whoever says the wake word near your microphone can save a note. Whatever can write to the folder can write a note as if it was yours |
| **A scheduled skill acts while nobody is there** | By itself a skill may only look things up. Anything else becomes a line for the owner. It runs only the file that was approved. The brief isn't made by a model, and VoiceDash only says that it's ready | What it found is in a file that isn't encrypted |
| **An old answer is wrong, or has instructions in it** | It's given again only for the same words, a kind of question whose answer lasts, and never for time, news, prices, software, your own things, health, law or money. It's only read out: no model gets it, and nothing it says is done | A wrong answer stays wrong for as long as it's kept. "Ask again" gets a new one |
| **A repository that starts programs when it's looked at** | Only folders you chose. Git runs without a shell, with hooks, pagers, filters, outside difference tools and file watchers off, and can't go online | An unknown flaw in Git |
| **Your calendar link leaks** | It's encrypted for your Windows account, only used over HTTPS, and never in a log, message or model | Any program running as you can decrypt it |
| **Someone takes the disk or copies the files** | The whole database is encrypted, with a random key that Windows protects for this account. There's no unencrypted fallback. Claude Code is told not to save conversations | Settings, app list and logs are readable; the logs leave out words. BitLocker covers those |
| **Another program on the PC reads the data** | The API key and the database's key are encrypted for the Windows account. The logs leave out words | Any program running as the same user can decrypt both keys, and read the memory of Claude Code |

## Not covered

- A PC that's already taken over, or an attacker who's an administrator.
- What Claude Code does once you approve its plan. It's a separate program that changes code with your rights. Read what
  it wants to do.
- What the local model server, Kiwix, Piper or the speech program (sherpa-onnx) do as programs. VoiceDash starts them for itself
  on this PC only; the last one runs in a process of its own that ends with VoiceDash. The Python
  packages for the Mike voice run with your rights.
- Old parts: NAudio 2.2.1 and Whisper.net 1.8.1 aren't the newest. Neither has a known security problem as of December 2026.

## Choices that make it safer

Restricted profile, Windows Hello for approvals, wake word off, a list of blocked sites, Claude off. All are in Settings, and
all can be enforced; see [policy.md](policy.md).
