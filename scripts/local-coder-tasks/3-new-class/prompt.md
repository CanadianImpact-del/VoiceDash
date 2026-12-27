Create `src/VoiceDash.Core/SpokenDuration.cs` with a public static class `SpokenDuration` in the namespace `VoiceDash.Core`.
It turns a spoken length of time into a `TimeSpan`, for a future timer:

    public static TimeSpan? Parse(string? text)

- Units are seconds, minutes and hours, singular or plural, and the short forms sec, secs, min, mins, hr and hrs.
- Amounts are digits ("90 seconds"), or words from "one" to "ninety nine" ("twenty five minutes"). "Twenty-five" works
  too. "A" and "an" mean one ("a minute", "an hour").
- Half: "half an hour" and "half a minute" are 30 minutes and 30 seconds. "An hour and a half" is 90 minutes, "two and a
  half hours" is 150 minutes, and the same works with minutes.
- Parts add up, from the largest unit to the smallest, with or without "and": "1 hour and 20 minutes", "one hour 5 minutes 10 seconds".
- Letter case, extra spaces and punctuation don't matter. `TextNormalizer.Normalize` gives lower case words with
  single spaces, and turns hyphens and commas into spaces.
- Return null for anything else: null or empty text, no number ("minutes"), no unit ("five"), extra words
  ("five minutes please"), a repeated or out-of-order unit ("5 minutes 5 minutes", "5 seconds 1 hour"), a zero total,
  or a total over 24 hours. A huge number must return null, not throw.
