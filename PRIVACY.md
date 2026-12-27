# Privacy

What VoiceDash hears, keeps and sends. It has no accounts, no ads and no usage reports, and its makers receive nothing.

## The microphone

- Nothing is heard before you accept the notice at the first start. Typing works without it.
- After that VoiceDash listens for its wake word, so **it hears everyone in the room**. Tell them. You can turn the wake word
  off in Settings; then it only listens after Ctrl + Alt + Space or the talk button, or while it waits for your answer.
- Sound becomes words on your PC. It's never sent anywhere and never saved.
- A phrase that isn't for VoiceDash is dropped after it was turned into words. With the wake word off it isn't even turned
  into words.
- A MIC ON sign and a red dot on the tray icon show when it's listening. While it's muted, Windows can still show the
  microphone as in use: VoiceDash keeps it open and throws the sound away.

## What goes out

| To | What | When |
| --- | --- | --- |
| Anthropic (Claude) | Your question or request, the earlier ones of that conversation, and the names of your dashboard's apps | You say something that isn't a known command, and Claude is on |
| Anthropic (Claude) | The text, title and address of a web page, without the part after `?` or `#` | You ask about the page; VoiceDash shows which site it's sending |
| The website itself | A normal request for that page, without your sign-in | You ask about the page |
| Open-Meteo | A city name | You ask about the weather |
| The site you name, or DuckDuckGo | Your search words, or what you copied | You ask for a search, or say "search this"; it opens in your browser |
| Hugging Face, GitHub, PyPI | A download request | A speech model, voice or program is needed for the first time |
| GitHub | A request for the list of releases, and the download | You ask an installed copy to update or go back. It never checks by itself |

Each of these sees your internet address, as any website does. What Anthropic does with your questions depends on how you
reach it: with your own Claude account through Claude Code, or with an API key. Its own privacy terms apply.

**What's taken out first.** Things that look like passwords, keys and card numbers are removed from pages and answers, and a
question that holds one isn't sent. It works by patterns, so an unusual secret can be missed: don't ask about pages that
show one. You can list sites whose pages are never read, and pages on your own network are refused unless you allow them.

**The local model** and the copy of Wikipedia, if you set them up, run on your PC and send nothing.

## What stays on your PC

In `%AppData%\VoiceDash`:

| File | What's in it | How long |
| --- | --- | --- |
| `history.db` | What kind of thing VoiceDash did, when, how long it took and whether you approved it. Not your words, what it typed, or what a page said | 90 days, or what you set in Settings |
| `voice.log` | When it heard something and how it was handled. Your words only if you turn that on | Starts again at 1 MB |
| `errors.log` | Errors, with secrets, page addresses and quoted words removed | Until you delete it |
| `feature-requests.md`, `claude-code-request.md` | Features you asked it to build, in the words of the request | Until you delete them |
| `settings.json`, `apps.json`, `token-usage.json` | Your settings, apps, and how much Claude was used | Until you delete them |
| `claude.key` | Your API key, encrypted for your Windows account | Until you remove it in Settings |
| `piper`, `piper-py`, `voices`, `models` | Downloaded programs, voices and speech models | Until you delete them |

If you use Claude Code, it keeps VoiceDash's conversations in its own folder under `%UserProfile%\.claude`. Questions about web
pages are asked without saving.

## Deleting it

Settings › Privacy › **Delete my data** removes the history, the logs, the feature requests, the token counts and VoiceDash's
Claude Code conversations. Your settings, apps, key and the downloads stay. To remove everything, uninstall VoiceDash and
delete `%AppData%\VoiceDash`: uninstalling leaves that folder.

What was already sent to Anthropic isn't deleted by this. That's done with Anthropic.
