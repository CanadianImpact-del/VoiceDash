# Baseline, 1 January 2027

What VoiceDash was on this day, before the changes of this year: the version, its tests, its speed and its known mistakes. It's what
later versions are compared with. The numbers are what was measured, and no targets. Mistakes that were repaired since say so.

## The version

| | |
|---|---|
| Commit | `cf119d03382defdbe37881029b7354f903b54d0d` on `main` |
| Release | None yet, so the program calls itself `0.0.0+cf119d0` |
| The copy in daily use | Built from the same commit. Until 1 January it was at `0ed0c19`, without the nine repairs of #21 |
| .NET | SDK 10.0.405, runtime 10.0.16. `global.json` takes 10.0.100 or any newer 10.0 |
| Windows | Needs Windows 10 version 1809 or later. Tested on Windows Server 2025 (GitHub) and Windows 11 |
| Packages | 20 chosen and 7 that come with them, all in the `packages.lock.json` files. For sound: NAudio.WinMM 2.2.1, Whisper.net 1.8.1, Microsoft.ML.OnnxRuntime 1.32.0, org.k2fsa.sherpa.onnx 2.0.4 |
| Database | Layout 6, encrypted with ChaCha20 |
| Microphone | The one Windows uses, at 16 kHz, 16 bits, one channel, in pieces of 32 ms. Speech begins at a likelihood of 0.5 for two pieces, and ends after 800 ms below 0.35, or after 15 seconds |

## Tests

From [GitHub's run for this commit](https://github.com/CanadianImpact-del/VoiceDash/actions/runs/53057991729). Its five required
checks and CodeQL are green. The same tests also pass on a PC, in about two minutes, when they run in groups at the same time.

| Tests | How many | Passed | Seconds |
|---|---:|---:|---:|
| VoiceDash.Core.Tests | 504 | 504 | 42 |
| VoiceDash.App.Tests | 223 | 223 | 529 |

They cover 78.3% of the lines and 69.3% of the branches; of `ActionPolicy.cs`, which holds the rules, 100% and 99.7%. GitHub's
machines have no microphone, graphics card or voice, so of the parts that hear and speak these are covered least. (Lowest of all are
the parts that handle other programs' windows, such as `Browser.cs`. The tests put made-up ones in their place.)

| File | Lines | Branches |
|---|---:|---:|
| `SpeechWorker.cs` | 0% | 0% |
| `LocalSpeechEngine.cs` | 7% | 3% |
| `PiperVoice.cs` | 10% | 4% |
| `WhisperTranscriber.cs` | 14% | 6% |
| `MicListener.cs` | 57% | 50% |
| `Speaker.cs` | 81% | 67% |
| `MicInput.cs` | 89% | 68% |

## Speed

| On GitHub, without models or other programs | |
|---|---:|
| Understands a phrase | 0.06 ms |
| Carries out a typed command | 0.32 ms |
| Hands a question to Claude | 0.44 ms |
| Finds the notes for a question, among 5,000 | 12.4 ms |
| Searches 50,000 questions | 22.4 ms |
| Keeps a question and its answer | 25.7 ms |
| Opens the history | 31.2 ms |

| On a PC with an RTX 3050, end of December 2026 | |
|---|---:|
| From starting it until the window is there | 1.8 s |
| From the end of a phrase until its words, with the quick speech model | 0.33 s |
| The same with the accurate one, which is used when the local model is off (six phrases, 1 January) | 0.74 to 1.0 s |
| From the last word said until something happens | 1.83 s |
| Processor while nothing happens | 6 to 8% of one core |
| Words right, with the quick model | 90.7% |
| Wake word missed | 0 of 20 |
| Woken by words that sound like it ("Wayne", "Do win") | 5 of 12 |
| Woken by other talk | 0 of 8 |

The 1.83 seconds are 0.8 s of waiting to be sure that you have finished, 0.33 s of recognition, and 0.7 s in which the words are on
screen before they count. The last four come from `tools/SpeechCheck --quick`, with made-up voices and noise, and each phrase by itself: how
well VoiceDash finds the beginning of a phrase isn't in them (see mistake 12). Nobody has measured a real room yet.

## The microphone and Stop, as tested

With a made-up microphone: none at the start, unplugged and plugged in again, another one chosen in Windows, one that can't be opened,
one that gives no sound, and what the screen says meanwhile, also while it's muted or speaking (`MicrophoneTests`). Emergency stop: while
words are being recognized, while they're on screen, and before each step of something longer (`EmergencyStopTests`, `NothingHangsTests`).

**Not tested:** Emergency stop in the middle of a phrase, and everything in [the release checklist](release-checklist.md) under
"Microphone". That takes a person, a room and a few microphones. Since then there's [a test for it](microphone-test.md) that says what to do.

## Known mistakes

| | What | How to see it | How bad | Who |
|---|---|---|---|---|
| 1 | The screen says "Listening" from the first moment, and not only once it can hear. The first time, while the speech model is downloaded, that's minutes | Start it with an empty `VOICEDASH_DATA` folder | Medium | Repaired |
| 2 | When listening can't start, such as without internet the first time, it's never tried again | The same without internet, then connect | Medium | Repaired |
| 3 | When Windows' privacy settings block the microphone, it doesn't say so. All it knows is "Check that it's plugged in" | Windows settings › Privacy & security › Microphone, turn off desktop apps | Medium | Repaired |
| 4 | Started without loudspeakers or a headset, it stays silent after one is plugged in | Turn off all sound outputs in Windows, start it, turn one on | Low | Repaired |
| 5 | With "Speak replies" off, the screen keeps saying "Heard: …" while a card waits for a click or a yes | Say "Dwayne, press enter" in Notepad | Low | Repaired |
| 6 | `voice.log` has no dates and says nothing about the microphone coming and going, so problems can't be looked up later | Read it | Medium | Repaired |
| 7 | Nothing shows how VoiceDash does with a real voice, room and microphone | [The microphone test](microphone-test.md), which nobody has done yet | High | A person with a microphone |
| 8 | Asking Claude, the weather, news, calendar, web pages, Git and GitHub: the rules are asked first, but what does it would also run without their permit | `DoorTests`, the list `WithoutPermit` | Medium | Repaired |
| 9 | No release was ever made, and nothing is signed. Installing, updating and going back were only tried by hand; since then GitHub tries them for every change to the installer | [Release checklist](release-checklist.md) | High | The repository's owner |
| 10 | When VoiceDash crashes, nothing makes sure that the program of a Piper voice ends too. Windows does that for its other helpers | `PiperVoice.cs` doesn't use `JobObject` | Low | Code |
| 11 | Talk or television right before the wake word becomes part of the phrase, and then it isn't for VoiceDash | Say something, and the command without a pause | To be measured | A person with a microphone |
| 12 | The name can fall off the beginning, when it's said softly and a pause follows. What's left is ignored | `voice.log` says `a command, without my name`. Found on 1 January with made-up voices in one long recording: 3 of 240 phrases, all from the same voice. With 0.96 s from before the beginning instead of 0.32 s it would have been none | Medium | Code, after a real [microphone test](microphone-test.md) |
| 13 | While others talk or a television is on, a phrase ends only when they pause too, or after 15 seconds | Say a command while a podcast is on. With made-up talk 10 dB softer, 20 of 60 phrases hadn't ended 1.5 s after the last word | Medium | Code, after a real microphone test |
| 14 | The installer left out Microsoft's C++ runtime. On a PC without it VoiceDash started, and never heard anything | Take the runtime off a PC that isn't needed, and install | High | Repaired |
| 15 | On a PC without a graphics card of its own, it used the accurate speech model all the same. A phrase took 30 to 80 seconds on the processor, and 12 to 40 on a laptop's Intel graphics. With the quick model it's 1.8, and 1.1 to 1.4 | Set `VK_DRIVER_FILES` to a file that doesn't exist, and start it | High | Repaired |
| 16 | After going back to a version that can't read the newer history, it said nothing about that, and reminders didn't come | Go back over a change of the database's layout | Medium | Repaired |

## Getting the same again

```powershell
git switch --detach cf119d0
dotnet restore --locked-mode
dotnet build -c Release --no-restore -warnaserror
dotnet test -c Release --no-build --settings coverage.runsettings --collect "XPlat Code Coverage" --logger trx --results-directory TestResults
python scripts/check-coverage.py TestResults --files
$env:VOICEDASH_SPEED = 1; dotnet test -c Release --no-build -m:1 --filter "FullyQualifiedName~SpeedTests" --logger trx --results-directory TestResults; $env:VOICEDASH_SPEED = $null
git switch main; python scripts/results.py TestResults
```

`main` can't be rewritten, so this commit stays. GitHub does the same on a fresh machine for each commit, and shows the numbers on
the page of the run. The settings, notes and history are in `%AppData%\VoiceDash` and not in the program's folder. An earlier program
opens them as long as the database has the same layout.
