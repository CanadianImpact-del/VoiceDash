The dashboard shows token counts through `TokenText.Short`. It sometimes shows "1000K" where it should show "999K",
and 12,960 tokens show as "13K" where they should show as "12.9K". A count must never be shown as more than it is.

Find the cause and fix it with the smallest change you can. Keep everything else, including `TokenText.Spoken`, as it is.
