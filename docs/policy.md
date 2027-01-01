# Company policy

An administrator can set rules for VoiceDash on a PC. They're read from `HKEY_LOCAL_MACHINE\Software\Policies\VoiceDash`,
which only administrators can write to, and they win over the user's own settings. Settings shows a locked choice as
"Managed by your organization". VoiceDash notices a change within a few seconds, without a restart.

## Setting it up

- **Group Policy:** copy `policy/VoiceDash.admx` to `C:\Windows\PolicyDefinitions` and `policy/en-US/VoiceDash.adml` to
  `C:\Windows\PolicyDefinitions\en-US` (or to your central store). The rules are under Computer Configuration >
  Administrative Templates > VoiceDash.
- **Intune:** import the same two files as custom administrative templates.
- **By hand, to try it** (in an administrator PowerShell):

  ```powershell
  New-Item 'HKLM:\Software\Policies\VoiceDash\ApprovedSites' -Force
  Set-ItemProperty 'HKLM:\Software\Policies\VoiceDash' Profile Restricted
  Set-ItemProperty 'HKLM:\Software\Policies\VoiceDash\ApprovedSites' 1 example.com
  ```

## Profiles

**Developer** is the default and allows everything VoiceDash can do, with its usual blocks and approvals.

**Restricted** allows approved apps, sites and commands only. It turns off typing and key presses (also in a browser's
find bar), building features, updating by command, the voice that runs in Python (Mike) and reading web pages. Claude is
off unless `AllowClaude` is 1, and then works with an API key only, never through Claude Code.

A user can also choose Restricted in Settings, with their own lists.

## Values

| Name | Type | What it does |
| --- | --- | --- |
| `Profile` | Text: `Developer` or `Restricted` | The profile. Not set: users choose. |
| `HistoryDays` | DWORD, 1 to 3650 | Days to keep the history. |
| `AllowClaude` | DWORD 0 or 1 | If you disable this, VoiceDash never sends anything to Claude. If you enable it, users can turn Claude on; in the Restricted profile it then works with an API key only. If you do not configure it, Claude is available in the Developer profile and off in the Restricted profile. |
| `AllowWakeWord` | DWORD 0 or 1 | If you disable this, VoiceDash only listens after the user presses Ctrl + Alt + Space or the talk button, or while it waits for an answer. Otherwise users choose. |
| `AllowLocalModel` | DWORD 0 or 1 | If you disable this, VoiceDash does not use a language model on the PC. Otherwise users choose. |
| `AllowPrivatePages` | DWORD 0 or 1 | If you disable this, questions about a web page never read pages on the PC itself or the local network. Otherwise users choose; it is off by default. |
| `AllowLogHeardWords` | DWORD 0 or 1 | If you disable this, the words VoiceDash hears are never written to voice.log. Otherwise users choose; it is off by default. |
| `AllowConversations` | DWORD 0 or 1 | If you disable this, VoiceDash never keeps the questions it is asked and their answers. If you enable it, users can turn that on, also in the Restricted profile. If you do not configure it, only users of the Developer profile can. It is off by default. |
| `RequireWindowsHello` | DWORD 0 or 1 | If you enable this, a click on Approve also asks for Windows Hello. Otherwise users choose. |

## Lists

Each is a key of its own under `VoiceDash`, holding text values with any names.

| Key | What it holds |
| --- | --- |
| `ApprovedApps` | The apps the Restricted profile may open and close, by full path, for example C:\Windows\System32\notepad.exe. Environment variables work. An app that is started with arguments needs them too: path, a space, arguments. Use ms-windows-store: for Microsoft Store searches and spotify: for Spotify. If you enable this with no entries, no app can be opened. |
| `ApprovedSites` | The sites the Restricted profile may open, for example example.com, which includes its subdomains. Add duckduckgo.com to allow web searches in the browser. For searches on the dashboard, add api.you.com and api.openverse.org here, and SearchWeb to the approved commands. For the pictures in the news, add cbc.ca. This limits what VoiceDash opens; it is not a filter for the browser. |
| `ApprovedCommands` | The kinds of command the Restricted profile accepts: AskClaude, Launch, CloseApp, OpenWebsite, BrowserControl, WindowControl, OpenFolder, Media, Timers, System, RunSkill. If you do not configure this, all of those are accepted. What skills may look at is off unless you list it here: ReadGit, ReadGitHub, ReadCalendar, ReadWeather, ReadNews, ReadHistory. So are notes: ReadMemory to use them, ChangeMemory to keep and forget them. And so are searches shown on the dashboard: SearchWeb. Users can ask for the headlines when ReadNews is listed, and for news about something when SearchWeb is. The pages themselves always open in the browser. If you configure this, users can only ask about the weather, which sends the name of a city, when ReadWeather is listed, and skills can only use Claude when AskClaude is. Other entries are ignored. |
| `BlockedSites` | Sites whose pages are never read or sent to Claude, for example bank.example. Users can add more. If an entry is not a valid site, no page is read at all. |
| `ApprovedSkills` | Skills the Restricted profile may run besides the ones that come with VoiceDash, each as the SHA-256 of its SKILL.md file, 64 hexadecimal digits (PowerShell: Get-FileHash). A file that changes needs a new entry. Other entries are ignored. |

## When a value is wrong

A value that can't be read or makes no sense counts as the stricter choice, never as "not set": an unknown profile is
Restricted, a wrong Allow value is 0, a wrong Require value is 1, wrong history days are 90 or the user's own number if
that's lower, and wrong entries in the approved lists are left out. If a blocked site can't be read, no page is read.

## What it doesn't do

The rules limit what VoiceDash does, not the PC. They don't stop someone from opening an app or a site by hand, and an
approved site can link to others. Someone who can replace VoiceDash's program files can get around them, so install it
where users can't write. Approve apps by full path, in folders users can't write to.
