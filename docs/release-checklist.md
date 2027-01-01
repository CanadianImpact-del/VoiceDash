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

### Searching on the dashboard

The tests use made-up results and no internet:

- [ ] "Search for pancake recipes": numbered cards come up and no browser opens. "Open the second one in the browser" opens that one.
- [ ] "Open the first one": its text comes up to be read, and "scroll down" moves it while the dashboard is in front. A page that can't be shown
      that way, such as one on Reddit, opens in the browser, and it says so.
- [ ] "What's in the news": six stories from CBC with their pictures, and the first three are read out. "Open the first one", "next story",
      "any news about the ferry".
- [ ] "Show me pictures of cars", "show the second one", "next picture", "back to the pictures", "close the pictures". It looks right in a small
      window and in full screen.
- [ ] Without internet: it says that it couldn't reach the service, and the search opens in the browser.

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

- [ ] With an NVIDIA or AMD card: `voice.log` says `accurate model` with less than 3,000 ms, and recognition takes about a second at most.
- [ ] With a laptop's integrated graphics only, or none: the quick model does all of it, in one to two seconds (1.1 to 1.8).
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

The Installer workflow uses every installer on a fresh Windows before there's a draft, and the draft gets the same files. It takes the C++
runtime off that machine first, installs, accepts the notice, has VoiceDash understand a spoken command, goes back a version, refuses a
package with one changed byte, updates, goes back once more with the older installer, and uninstalls. What VoiceDash was asked to remember
has to be there each time. The version before is the last published one, or a build of the same source until there is one.
`scripts/try-installer.ps1` does the same on your PC. This is left for a person:

- [ ] Download it with a browser, on a PC that never had VoiceDash. Windows warns about unsigned programs; "More info" shows "Run anyway".
- [ ] Without the C++ runtime it asks before it installs that, and then Windows asks, with Microsoft as the publisher.
- [ ] Update a copy with your own settings, notes and history. Make a copy of `%AppData%\VoiceDash` first.
- [ ] Uninstalling also removes its start with Windows.

To try an update by hand, put the packages of both versions and a `releases.win.json` with both in a folder, and start the installed copy
with `VOICEDASH_DATA` (the full path of an empty folder) and `VOICEDASH_UPDATES` (that folder) set. Build with
`-PackageId VoiceDashInstallTest` to keep it apart from a real installation.

## The release

1. On `main`: `git tag v1.0.0`, then `git push origin v1.0.0`.
2. Actions › Release runs all checks, builds the installer, tries it, and makes a **draft**. Nobody gets it yet.
3. Download the installer from the draft and check it as its notes say. Install it once.
4. To let a few people try it first, publish it as a pre-release: it can be downloaded, but no installed copy updates to it.
5. Publish it, or take the pre-release mark off. The files stay the ones that were tried. From then on installed copies can update to it.

### When something goes wrong

| When | What to do |
|---|---|
| There's no draft | Nobody has it. Actions › Release says which step failed, and shows VoiceDash's own logs if it was the installer. Repair it with a pull request, delete the tag (`git push --delete origin v1.0.0`) and set it again |
| In the draft or the pre-release | Delete it and its tag. If anybody has downloaded it, the repaired one gets a higher number |
| After publishing | Mark it as a pre-release: from that moment nobody updates to it. Publish a repaired version with a higher number. Who has the bad one says "go back to the previous version", or runs the older installer from the Releases page if it doesn't start |

Going back keeps settings, notes, history and reminders. Only after a version that adds to the tables in `DatabaseTables` can the older one
not read the history and reminders. It says so, leaves them alone, and the next update brings them back. Say that in the release notes of
such a version.

### Who can do what

- Tag: only the repository's owner, and only a commit on `main`, which needs a pull request with green checks. `release.yml` checks both.
- Draft: only the job "Draft release" may write to the repository. It runs none of this repository's code and handles finished files.
- Publish: a person with write access, by hand. No workflow does it.
- Sign: only a release gets the signing secrets, and only the step that builds it. A rehearsal in a pull request doesn't.

## Signing

Builds are unsigned, and the release notes say so. What Microsoft said on 1 January 2027 about
[the ways to sign](https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options) and
[who can use Artifact Signing](https://learn.microsoft.com/azure/artifact-signing/quickstart):

- Azure Artifact Signing costs about $9.99 a month. A private person has to live in the USA or Canada and show an ID.
- The name on that ID and the city, province and country are in the certificate, so anyone can read them in every signed file.
- Windows may still warn at first, until enough people have used files from the same publisher. A certificate from elsewhere costs $150 to
  $300 a year and changes nothing about that.

With an account, add these repository secrets and the next release is signed: `AZURE_TENANT_ID`, `AZURE_CLIENT_ID`, `AZURE_CLIENT_SECRET`,
and `SIGNING_METADATA` with `{"Endpoint": "...", "CodeSigningAccountName": "...", "CertificateProfileName": "..."}`. This step hasn't been
tried, because there's no account yet. Take out the word "unsigned" here and in the README then.

- Make an app registration only for this, with the role "Artifact Signing Certificate Profile Signer" and nothing else.
- Let its client secret expire after six months at most. To change it: make a new one in Azure, replace the GitHub secret, delete the old one.
- If it may have leaked: delete it in Azure first, then revoke the certificate, then publish a new version.
