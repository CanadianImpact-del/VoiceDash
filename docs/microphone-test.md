# The microphone test

VoiceDash listens all day, in a real room, through whatever microphone is there. The automatic tests use a made-up one. This page says
what they cover, what a person has to try, and what nobody has tried yet.

## Doing the test

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\microphone-test.ps1
```

You need a build of this folder (`dotnet build -c Release`), a microphone, and about ten minutes. The test tells you what to say and do,
and reads in `voice.log` what became of it. Any part can be skipped with `s`. With a second microphone, such as a Bluetooth headset, do
the parts again that matter for it.

- It asks you to exit your own VoiceDash first, because both would answer. It has a data folder of its own, so your settings, history and
  notes aren't touched, and nothing goes to Claude.
- No sound is kept. The words are in that data folder, to be compared with what you were asked to say, and the folder is deleted at the
  end (`-Keep` leaves it there).
- What stays is a page with numbers in Documents. It also has the phrases of the test that were missed or misheard, what was understood
  instead, and what you write yourself about the microphone and the room.

## What is covered

| | Tested by itself | In the guided test |
|---|---|---|
| From the start until it listens | `It_says_that_it_listens_only_once_it_does` | At the beginning, with the time it takes |
| No internet the first time, or a wrong file | `Without_internet_it_tries_again_by_itself_and_not_for_a_wrong_file` | No |
| No microphone at the start | `There_was_none_at_the_start` | No |
| Blocked by the privacy settings of Windows | `One_that_Windows_blocks_is_left_alone_until_its_allowed`, `Blocked_by_Windows_it_says_so_and_opens_the_right_settings` | Part 13 |
| Can't be opened, or gives no sound | `One_that_cant_be_opened_is_tried_again`, `One_without_any_sound_is_as_good_as_none` | No |
| Unplugged and plugged in again | `Unplugged_and_plugged_in_again`, `It_says_so_and_goes_on_when_it_works_again` | Part 10, with the time until it's noticed and until it hears again |
| Another one chosen in Windows | `It_goes_along_with_what_is_chosen_in_Windows`, `Another_one_takes_over` | Part 11 |
| A Bluetooth headset | No | Parts 1 and 10, done with one |
| Sleep | No | Part 12 |
| Your voice: normal, quiet, fast, slow, a long phrase | Speech check, with made-up voices | Parts 1 and 4 |
| Finding where a phrase begins and ends | Speech check, "one long recording" | All parts. `Without the name` counts commands whose beginning was lost |
| Across the room | No | Part 2 |
| A fan, music or television while you talk | Speech check, with made-up noise and voices | Part 3 |
| Talk and television that aren't for it, and words like "Wayne" | Speech check | Parts 5, 6 and 7 |
| Typing | No | Part 8 |
| A phrase that doesn't end | `Endless_speech_is_cut_at_the_limit` | No |
| Turned down or muted in Windows | `Says_once_that_the_microphone_is_quiet`, `A_muted_microphone_is_mentioned_once_and_never_changed` | No |
| Emergency stop or mute in the middle of a phrase | `Half_a_phrase_is_forgotten_when_the_microphone_goes_or_is_paused` | Part 9 |
| Emergency stop while words are recognized or on screen, and before each step of what they ask for | `EmergencyStopTests`, `NothingHangsTests` | No |
| It hears its own voice | No. The microphone is off while it speaks | No: it doesn't speak in this test. [Release checklist](release-checklist.md) |

Speech check is `tools/SpeechCheck`, which GitHub runs every month. It also takes your own recordings, which stay on your PC: a `.wav` with a
`.txt` of its words in `tools/SpeechCheck/recordings`.

## What `voice.log` says

It's in the data folder, `%AppData%\VoiceDash`. Every line begins with the date and time.

| Line | Meaning |
|---|---|
| `VoiceDash 1.0.0 starts`, `VoiceDash ends` | A start without an end before it: VoiceDash crashed, or was ended by Windows |
| `microphone NotAccepted` | The notice wasn't accepted yet, so the microphone is off |
| `microphone Starting` | The speech models are being loaded or downloaded, and no sound has come yet. Also when a failed start is tried again |
| `microphone Listening` | Sound comes in. The time since `Starting` or `Unavailable` is how long it took |
| `microphone changed` | Sound now comes from another one, without a break |
| `microphone Muted` | By you, or by Emergency stop |
| `microphone Unavailable` | There's none, or listening couldn't start: then `errors.log` has the reason. `blocked by Windows`: the privacy settings |
| `heard 312 ms for 2.3 s` | A phrase for VoiceDash. Recognizing it took 0.312 seconds. The phrase was 2.3 seconds long, with a moment before and after it |
| `ignored 290 ms for 3.1 s` | Talk without the name (`not addressed to me`), a noise (`no words`), or something that is a command in itself (`a command, without my name`): then the name may have been missed |
| `whisper runtime: Vulkan, quick model 292 ms` | How long the model takes for a second of silence, tried after loading it. Under 800 ms there's time for the accurate model too, which stays if it needs less than 3 seconds. `Vulkan` only means that there's a library for graphics cards, not that there's a card |

Never the name of a microphone, never sound, and words only if that's turned on in Settings.

## Results

None yet. After a test, a line goes here, without names of people:

| Date | Version | Microphone and room | Normal | Three meters | With noise | Woken by other talk | Hears again after |
|---|---|---|---|---|---|---|---|

What's good enough is decided when there are a few of these. Until then the numbers that decide when a phrase begins and ends
([baseline](baseline.md)) stay as they are.
