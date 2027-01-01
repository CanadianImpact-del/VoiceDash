# Release checklist

CI covers what can be tested without a person. This is the rest. Use a normal PC with a microphone; a separate Windows
account or a virtual machine keeps your own VoiceDash out of it.

## Before the tag

1. `CHANGELOG.md` has a heading for the version, such as `## 1.0.0 - 2027-01-15`, with what changed.
2. The pull request is merged, and CI and CodeQL are green on `main`.
3. The newest speech check (Actions › Speech check, or `dotnet run --project tools/SpeechCheck -c Release`) isn't worse
   than the last one. The first, `--quick` on 27 December 2026: 91.1% of the words right, 0 of 20 wake words missed, 7 of 12
   false starts from words that sound like it ("Wayne", "Do win"), 0 of 8 from other talk. "One long recording" was added on 1 January
   2027, with 0 of 5 wake words missed.
4. `dotnet run --project tools/ModelCheck -c Release -- <llama-server.exe> <model.gguf> <kiwix-serve.exe> <wikipedia.zim>`
   passes, on a PC with the local model. So does Actions › Do the tests guard the safety rules,
   if `ActionPolicy.cs` has changed.
5. Everything below was tried on a build from `./scripts/build-release.ps1 -Version 1.0.0 -Output C:\temp\release`.

### Microphone

- [ ] `scripts/microphone-test.ps1`, which tells you what to say and do. The numbers aren't worse than the last ones in
      [microphone-test.md](microphone-test.md).
- [ ] First start: the notice comes first, and nothing is heard before you accept.
- [ ] Wake word and a command from across the room; two phrases in a row; a phrase with a long pause.
- [ ] Only the wake word, and the command a moment later. Ctrl + Alt + Space, and a command without the wake word.
- [ ] After an answer, "and tomorrow?" without the wake word is heard while the seconds count down, and not after that.
- [ ] MIC ON sign and red dot come and go with mute, Ctrl + Alt + Space, and the wake word setting.
- [ ] Unplug the microphone while it listens. The MIC ON sign goes off and the screen says so, and still does after a typed
      question. Plugged back in, it hears you by itself. Try it with a wireless one too, which takes a few seconds.
- [ ] Choose another microphone in Windows: it goes along, and says which one it uses now.
- [ ] VoiceDash doesn't answer its own voice, with loudspeakers on.
- [ ] With the other sound devices turned off in Windows: unplug the headset in the middle of an answer. It listens again at
      once, or says that the microphone is gone. Plugged in again, it speaks.
- [ ] Started without any microphone: it says so, and typing works. Plug one in: it hears you.
- [ ] Started without anything to play sound on: replies are on screen. Plug a headset in: it speaks.
- [ ] Started without internet and with an empty `VOICEDASH_DATA` folder: it says that it can't listen and keeps trying. Connect: it listens.

### Approvals and typing

- [ ] "Press enter" in Notepad shows a card. Saying "yes" or "approve" does nothing; clicking does it. Leave one for 30
      seconds: it expires.
- [ ] The same with Windows Hello turned on: it asks, and cancelling it means no.
- [ ] In Edge, Chrome and Firefox: "click" with a link's name, and "click the first video" on YouTube. A Submit button shows a card first.
- [ ] Nothing is typed into PowerShell, a password box, or a program running as administrator.

### The browser

The tests use a made-up browser. In Edge and in Chrome or Firefox, with a few tabs open:

- [ ] "Go to Wikipedia in this tab", "search this site for tomatoes", "find history on this page", "scroll down".
- [ ] "Go to tab 2", "next tab", "go to the" and a word from a tab's title, "open a new tab", "close this tab in Edge".
- [ ] "Go to Wikipedia and scroll down": it scrolls the new page, not the one before.
- [ ] In the Restricted profile, with `wikipedia.org` approved: "go to Wikipedia in this tab" opens a new tab, because it may not
      type an address. Any other site is refused.

### Claude, for real

The tests use a stand-in for Claude. A few minutes with the real one show what they can't:

- [ ] "Tell me a joke", then "another one", then "you already told me that": three different answers.
- [ ] "What did I just ask you?" is answered from the conversation.
- [ ] "Build me a sample website for a bakery", after talking about it: a card, and nothing before the click.
- [ ] A question about today's news is answered, or it says that it can't know.
- [ ] Emergency stop in the middle of a long answer, and right after "summarize this page": it's silent at once and stays silent.
      Right after "open Notepad and type hello": Notepad may open, but nothing is typed.
- [ ] With the internet off: it says so in a sentence, and commands still work.

### Graphics card

- [ ] With an NVIDIA, AMD or Intel card: `voice.log` says `whisper runtime: Vulkan`, and recognition takes about a second at most.
- [ ] Without a usable graphics card: it still understands, more slowly.
- [ ] With the local model on: both fit into memory, and it stops after the idle time.

### Speed

CI measures the rest. These depend on the PC, so try the version before as well, in turns. In brackets: December 2026.

- [ ] From starting it until the window is there: under 3 seconds (1.8).
- [ ] From the end of a phrase until its words: about a second at most in `voice.log`, with a graphics card (0.33 with the quick model,
      0.74 to 1.0 with the accurate one).
- [ ] After five minutes without a word: under 15% of one core (6 to 8). In Task Manager that's 15% divided by the number of cores.
- [ ] Memory after a day: under 250 MB (140 at the start, 199 after 2,000 commands, 158 after 6,000).

### Windows

- [ ] Tray: closing the window keeps it running, double-click shows it, Exit ends it and no `piper` or `llama-server` stays.
- [ ] Sleep and resume, and lock and unlock: it listens again, and the hotkey works.
- [ ] Two monitors, also with different scaling: full screen on the right one; unplug the one it's on.
- [ ] Start with Windows: after signing in it starts hidden, once.

### Installing

- [ ] The installer runs on a PC that never had .NET or VoiceDash. Windows shows its warning for unsigned programs.
- [ ] "Update yourself" goes to this version from the one before, after a click. The settings are still there.
- [ ] "Go back to the previous version" works too, and the settings are still there.
- [ ] Uninstalling removes the program, its shortcut and its start with Windows, and leaves `%AppData%\VoiceDash`.

An update can also be tried before publishing: put the packages of both versions and their `releases.win.json` in a folder,
and start the installed copy with `VOICEDASH_DATA` (the full path of an empty folder) and `VOICEDASH_UPDATES` (that folder) set. Build with
`-PackageId VoiceDashInstallTest` to keep it apart from a real installation.

## The release

1. On `main`: `git tag v1.0.0`, then `git push origin v1.0.0`. Only the repository's owner can start it.
2. Actions › Release runs all checks and makes a **draft**. Nobody gets it yet.
3. Download the installer from the draft and check it as its notes say. Install it once.
4. Publish the draft. From then on installed copies can update to it.

If something is wrong after publishing: unpublish or delete the release, so nobody else gets it. Then publish a fixed version
with a higher number. People who have the bad one can say "go back to the previous version".

## Signing

Builds are unsigned, and the release notes say so. With an Azure Artifact Signing account, add these repository secrets and
the next release is signed: `AZURE_TENANT_ID`, `AZURE_CLIENT_ID`, `AZURE_CLIENT_SECRET`, and `SIGNING_METADATA` with
`{"Endpoint": "...", "CodeSigningAccountName": "...", "CertificateProfileName": "..."}`. This step hasn't been tried, because
there's no account yet. Take out the word "unsigned" here and in the README then.
