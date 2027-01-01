# VoiceDash

A Windows dashboard you talk to or type into. It opens and closes apps, works your browser, answers out loud and in text, can
hand questions to Claude, and starts when you sign in.

Speech is turned into words on your own PC. See [PRIVACY.md](PRIVACY.md) for what's kept and what goes out.

## Getting it

There's no published release yet, so build it from source. You need Windows 10 (1809) or 11, the
[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), and Microsoft's
[Visual C++ runtime](https://aka.ms/vs/17/release/vc_redist.x64.exe), which most PCs have already.

```powershell
git clone https://github.com/CanadianImpact-del/VoiceDash
cd VoiceDash
dotnet build src/VoiceDash.App -c Release
.\src\VoiceDash.App\bin\Release\net8.0-windows\VoiceDash.exe
```

(The folder is still called `net8.0-windows`, because updating and starting with Windows point there.)

The first start shows what VoiceDash hears and sends before it listens, then downloads a speech model (150 MB) and a voice.
On a PC with a fast graphics card it gets a more accurate one as well (515 MB).

Once there are releases, the installer is on the [Releases](https://github.com/CanadianImpact-del/VoiceDash/releases) page.
Builds are unsigned for now, so Windows warns about them; the release notes say how to check the download. "Dwayne, update
yourself" then installs the newest one, and "go back to the previous version" undoes that.

## What you can say

Start with "Dwayne" (you can change the word in Settings), or press Ctrl + Alt + Space. Typing the same things works too.

- **Apps:** "open Spotify", "close Notepad", "bring Edge to the front", "make it fullscreen", "open my downloads"
- **Searching:** "search for pancake recipes", "show me pictures of cars". What's found comes up on numbered cards on the dashboard, without a browser and without Claude: "show the second one", "next picture", "open it in the browser", "close the results". A page you open is there to read, without everything around it; one that can't be shown that way opens in the browser. Pages are found by You.com. Pictures are found with [Openverse](https://openverse.org), which has those whose makers let others use them; VoiceDash is made using Openverse but is not endorsed or certified by it. "Google cats" and "search for cats in Edge" open the browser, and so does any search when the service has no answer
- **News:** "what's in the news" shows CBC's top stories and reads out the first three. "Open the first one" and "scroll down" to read. "Any news about the ferry" searches for it
- **Browser:** "go to YouTube", "new tab", "next tab", "scroll down", "find pirates on this page"
- **Clicking on web pages:** "click Sign in", "press the Subscribe button", "click the first video", "open the third link"
- **Typing:** "type hello", "press tab", "press enter"
- **Music and video:** "play my latest playlist", "pause the video", "next"
- **The PC:** "volume to 40 percent", "mute", "dim the screen", "how much battery is left", "lock my computer"
- **Timers and reminders:** "set a pasta timer for 12 minutes", "how long is left", "remind me at 4 to call Sam", "remind me a week from now about the dentist", then "the day before"
- **Facts:** "what time is it", "what's the weather tomorrow", "summarize this page"
- **Morning brief:** "what's today's brief", "skip", "tell me more about the news", "tell me more about the failed builds", "turn on the morning brief at 7:30 AM", "turn off the morning brief", "what's scheduled"
- **History**, once you turn it on: "have I asked this before", "what did you say about Peru last week", "forget that answer", "ask again"
- **Memory:** "remember that my dentist is on Queen Street", "what do you know about my dentist", "forget that...", "tidy my notes", "undo that"
- **Websites:** "make a website about my bakery". Claude writes one page; it's saved under `VoiceDash websites` on your D drive (or in your user folder if there is none) and opens in your browser. It isn't put on the internet.
- **Bigger websites:** "plan a website for my bakery". After a click, VoiceDash makes a folder with a design template and opens Claude Code in it, which interviews you and writes a design. No website code is written until you approve it. For the looks it uses [UI UX Pro Max](https://github.com/nextlevelbuilder/ui-ux-pro-max-skill) (MIT), in that folder only.
- **Bigger jobs:** "work on my sales spreadsheet: make a pivot table by month and a graph", or "explain beam deflection in depth". VoiceDash finds the file, shows you which one, and after a click opens Claude Code with a copy of it in a new folder under `VoiceDash work`. It shows a plan first. When it's done, VoiceDash says what stands out and opens the result. Pivot tables need Excel. What's in the file goes to Claude.
- **Skills:** "run my standup", "how is VoiceDash going", "wrap up my day", "learn my week", and routines of your own: "make a skill for...", "what skills do you have". See [docs/skills.md](docs/skills.md).
  They can use your Git projects, GitHub and calendar once you choose them in Settings
- **Anything else** goes to Claude, or start with "hey Claude". It needs Claude Code signed in, or an API key.
- **New features:** "add a feature to rename files" opens Claude Code on the source code, with a plan first. Only in a copy
  built from source.

The dashboard also shows today's brief, timers and reminders, skills and memory in four small panels. Hide any of them with ✕;
"Panels" brings them back. They make room while there's something a search found.

For a more natural voice, open Settings and compare them: they all run on your PC, and the names are hidden until you choose.

After a spoken answer you have a few seconds to ask something else without "Dwayne"; a countdown shows how long. "Stop" ends it.
Doing things (opening, typing, closing...) always needs the word.

## Safety

- Some things need a click on Approve, because anyone near the microphone could say them: Enter outside a browser, approving
  code, building features, updating, and buttons on web pages that buy, send, delete, install or allow something. Windows Hello can be required too.
- VoiceDash doesn't type into terminals, password boxes or programs running as administrator.
- A question about a web page can't make VoiceDash do anything, whatever the page says.
- Things that look like passwords, keys and card numbers are taken out before anything goes to Claude.
- Every program, voice and model it downloads is checked against a known hash.
- The **Restricted** profile allows approved apps and sites only. Organizations can enforce it: [docs/policy.md](docs/policy.md).

[docs/threat-model.md](docs/threat-model.md) says what this doesn't protect against. To report a security problem, see
[SECURITY.md](SECURITY.md).

## Local model (optional, off by default)

VoiceDash can try a small model on your own PC before Claude, for phrases that aren't a known command. Install llama.cpp, download a `.gguf` model, then set both paths in Settings › Local model and turn it on.

- The order is: built-in commands, the local model, Claude. "Hey Claude, ..." and questions about a web page always go to Claude.
- Jokes and stories go to Claude too, as does anything about the answer before ("you already told me that", "that's wrong"): the local model hears one sentence at a time and always says the same. For the latter, the local model's last answer goes to Claude along with your words.
- The model can run one tool from `ToolRegistry`, answer small talk, or pass. Anything unexpected (a slow reply, bad JSON, an unknown tool, a server error) goes to Claude. Closing an app still asks first.
- `llama-server` starts with the first phrase that needs it, and stops after 5 minutes without one. Claude answers while it loads.
- While it's on, speech recognition uses only the quicker `base.en` model, to leave the graphics card's memory to the local model.
- `history.db` notes who handled each phrase, how long it took and the outcome, without the words.

### Looking facts up without the internet

The local model can also answer from a copy of Wikipedia on your PC. Download [kiwix-tools](https://download.kiwix.org/release/kiwix-tools/) and a `.zim` file from [Kiwix](https://download.kiwix.org/zim/wikipedia/) (`wikipedia_en_all_mini` has the introduction of every article, about 13 GB), then set both paths in Settings › Local model.

The model names the article to read, `kiwix-serve` finds it along with the best search matches, and the model answers only from those. If the answer isn't there, Claude gets the question. Questions about what happened lately, prices and "who is ... now" always go to Claude, because the copy is as old as its download.

### Is a big local model any good at coding?

`scripts/test-local-coder.ps1 -LlamaServer <path> -Model <path>` gives a large model three small tasks in `src/VoiceDash.Core`, runs the tests on what it writes, and prints a verdict. Each task has its own temporary worktree and branch; nothing is pushed. It shows every change and asks before running a task's code (`-AutoRun` skips the question). `scripts/test-local-coder.selftest.ps1` checks the script itself without a model.

## Layout

- `src/VoiceDash.Core`: the logic that doesn't need a window or a microphone: understanding commands, the rules on what may
  run (`ActionPolicy`) and the permits they give (`Permit`), policy, the secret filter, checked downloads, page fetching and
  the history.
- `src/VoiceDash.App`: the windows, microphone, speech, browser control, Claude and updates. `CommandCenter.cs` makes the parts
  and connects them. What's said goes from `Transcribing` to `Listening` and on to `Phrases`, which has commands carried out;
  what's no command goes to `Answering`. What VoiceDash can do for you is in `Features`, a class for each kind of thing, and
  `Abilities.cs` asks the rules before any of them gets to work. `Services/AppServices.cs` lists what the tests replace.
- `tests/VoiceDash.Core.Tests`, `tests/VoiceDash.App.Tests`: the tests. The App tests run a whole VoiceDash with a made-up PC
  around it, and one opens the real window with a data folder of its own. `tests/FakeClaude` stands in for Claude Code.
- `tools/SpeechCheck`: measures word accuracy and missed and false wake-ups. See the top of its `Program.cs`.
- `tools/ModelCheck`: puts 50 spoken requests to the real local model and counts what it gets wrong. Nothing is carried out.
- `tools/VoiceCheck`: measures how soon and how fast each voice speaks on your PC, and which words are hard to understand.
- `policy`: templates for Group Policy and Intune.
- `scripts`: new branches, coverage, the numbers of a test run, package checks, building and trying the installer, the microphone test, and trying a local model on coding.
- `.github/workflows`: CI, CodeQL, the monthly speech check, releases, trying each installer on a fresh Windows, making a test branch, and a check that the tests guard the safety rules, which is
  only started by hand.

## Working on it

1. Make a branch from `main`: `.\scripts\new-branch.ps1 "wake word tuning"` (or Actions › Create test branch › Run workflow).
2. Commit and push. CI runs on each push.
3. Open a pull request into `main`. Merge once CI is green.

What CI checks, to run before pushing:

```powershell
dotnet build -c Release -warnaserror
dotnet test -c Release --no-build --settings coverage.runsettings --collect "XPlat Code Coverage" --results-directory TestResults
python scripts/check-coverage.py TestResults
$env:VOICEDASH_SPEED = 1; dotnet test -c Release --no-build -m:1 --filter "FullyQualifiedName~SpeedTests"; $env:VOICEDASH_SPEED = $null
dotnet format --verify-no-changes
.\scripts\check-packages.ps1
```

One of the tests opens VoiceDash's own window for a few seconds. Leave it alone: when somebody closes it, that test fails.

Three kinds of tests look after the whole, for changes that shouldn't change what VoiceDash does:

- `RecordedTests` plays the conversations in `tests/VoiceDash.App.Tests/Recorded`, and everything VoiceDash says, shows and does
  has to be the same, in the same order. If a change is meant, run them with `VOICEDASH_RECORD` set to 1, which writes the files
  again, and read the difference before you commit it.
- `StructureTests` keeps classes and interfaces small and independent of each other. What isn't yet is on a list there, which may
  only get shorter.
- `SpeedTests` has limits for what people wait for. It only measures with `VOICEDASH_SPEED` set, as above.

Keep the tests few. One belongs here when it guards safety, somebody's data, or something that has really broken. For a new
phrase, one or two examples are enough, and what a whole sentence does is best shown in a recorded conversation.

After changing a package, `dotnet restore` updates the `packages.lock.json` files; commit them too. Close a VoiceDash that runs
from the same folder first, because its files are locked. To try a build without touching your own data, set `VOICEDASH_DATA` to
the full path of an empty folder before starting it. VoiceDash doesn't start when it isn't a full path.

The numbers and known mistakes that changes are compared with: [docs/baseline.md](docs/baseline.md). How well it hears you, with a
test that tells you what to say: [docs/microphone-test.md](docs/microphone-test.md). Releases:
[docs/release-checklist.md](docs/release-checklist.md). What changed: [CHANGELOG.md](CHANGELOG.md). What VoiceDash uses
from others, and their licenses: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). VoiceDash itself has no license yet.
