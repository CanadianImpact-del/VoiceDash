Teach the parser a new command: reading out what's on the clipboard.

- Add `ReadClipboard` to the `CommandKind` enum, with a short summary comment like the others.
- `CommandParser.Parse` must return `new VoiceCommand(CommandKind.ReadClipboard)` for these phrases, with "my", "the" or
  no word before "clipboard", and with "what's", "whats" or "what is":
  - what's on my clipboard / what's in my clipboard
  - read my clipboard
  - what did I copy
- The wake word and polite words are already removed, and the text is lower case without punctuation (apostrophes stay),
  by the time the variable `text` is compared with sets such as `Time` and `Date`.
- Other sentences that contain the word "clipboard" must keep the meaning they have now.
