# VoiceDash

A Windows dashboard that launches apps by voice, replies out loud and in text, can hand questions to Claude, and starts when you sign in.

## Layout

- `src/VoiceDash.Core`: the logic that doesn't need a window or a microphone, so it can be tested anywhere: command parsing, app matching, the apps.json store, auto-start, yes/no confirmations, and preparing text for speech.
- `tests/VoiceDash.Core.Tests`: xUnit tests, mostly edge cases.
- `.github/workflows/ci.yml`: builds and tests on Windows for every push to `main`, `feature/*`, `fix/*` and `experiment/*`, and for every pull request into `main`.
- `.github/workflows/new-branch.yml`: creates a test branch from the Actions tab.
- `scripts/new-branch.ps1`: does the same from your PC.

## Working on a feature

1. Make a branch from `main`: `.\scripts\new-branch.ps1 "wake word tuning"` (or Actions › Create test branch › Run workflow).
2. Commit and push. CI runs on each push.
3. Open a pull request into `main`. Merge once CI is green.

Run the tests locally with `dotnet test`.

## Local model (optional, off by default)

VoiceDash can try a small model on your own PC before Claude, for phrases that aren't a known command. Install llama.cpp, download a `.gguf` model, then set both paths in Settings › Local model and turn it on.

- The order is: built-in commands, the local model, Claude. "Hey Claude, ..." and questions about a web page always go to Claude.
- The model can run one tool from `ToolRegistry`, answer small talk, or pass. Anything unexpected (a slow reply, bad JSON, an unknown tool, a server error) goes to Claude. Closing an app still asks first.
- `llama-server` starts with the first phrase that needs it, and stops after 5 minutes without one. Claude answers while it loads.
- While it's on, speech recognition uses only the quicker `base.en` model, to leave the graphics card's memory to the local model.
- `%AppData%\VoiceDash\routing.log` gets a line per phrase: time, who handled it, how long it took, and the outcome. The words are left out unless you set `RoutingLogWords` to `true` in `settings.json`.

### Looking facts up without the internet

The local model can also answer from a copy of Wikipedia on your PC. Download [kiwix-tools](https://download.kiwix.org/release/kiwix-tools/) and a `.zim` file from [Kiwix](https://download.kiwix.org/zim/wikipedia/) (`wikipedia_en_all_mini` has the introduction of every article, about 13 GB), then set both paths in Settings › Local model.

The model names the article to read, `kiwix-serve` finds it along with the best search matches, and the model answers only from those. If the answer isn't there, Claude gets the question. News, prices and "who is ... now" always go to Claude, because the copy is as old as its download.

### Is a big local model any good at coding?

`scripts/test-local-coder.ps1 -LlamaServer <path> -Model <path>` gives a large model three small tasks in `src/VoiceDash.Core`, runs the tests on what it writes, and prints a verdict. Each task has its own temporary worktree and branch; nothing is pushed. It shows every change and asks before running a task's code (`-AutoRun` skips the question). `scripts/test-local-coder.selftest.ps1` checks the script itself without a model.

## Edge cases covered

- **Commands:** wake word with or without "hey", punctuation and odd spacing, polite filler ("can you … please"), "the … app", curly quotes and apostrophes, the wake word inside an app name ("computer management"), "start over" not read as launching an app called "over", "stop" alone meaning no but "stop spotify" meaning close, "open" with nothing after it, "hey Claude" with no question, the wake word set to "Claude", very long input.
- **App matching:** names vs aliases, spaces ignored ("vs code" = "VSCode"), one word of a long name, two apps sharing a word or alias (asks which instead of guessing), Notepad vs Notepad++, misheard words ("spotfy", "crome"), short words not fuzzed ("cod" never becomes "code"), empty lists, very short app names.
- **apps.json:** missing, empty or `null` file, corrupt JSON (set aside as a backup, startup continues), half-filled entries skipped, hand edits with comments and trailing commas, Unicode and spaces in paths, saving into folders that don't exist, no half-written file if a save is interrupted, the same phrase on two apps.
- **Auto-start:** path with spaces quoted, no double quoting, enabling twice, disabling when already off, app moved since auto-start was turned on (repaired), repair never turns it on by itself, path case differences.
- **Confirmations:** yes approves only once, no cancels, yes with nothing pending, a late yes expires, yes right at the time limit, background noise keeps waiting, a new command drops the question, a newer question replaces an older one, clock going backwards.
- **Speech:** markdown, links and URLs not read aloud, code blocks skipped, sentences split while a reply is still streaming in, decimals ("3.5") and "e.g." not treated as sentence ends, ellipses, streamed text split mid-word.
