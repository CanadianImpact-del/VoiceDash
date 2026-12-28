# Security

## Reporting a problem

Please don't describe a security problem in a public issue. Report it privately instead:
[Security › Report a vulnerability](https://github.com/CanadianImpact-del/VoiceDash/security/advisories/new).
Only the maintainer sees it there.

If that page isn't available, open an issue that only says you'd like to report a security problem, without any details, and
the maintainer will arrange a private way.

Useful to include: the version (Settings › Version), what you did, what happened, and what an attacker could gain. Please
leave out real passwords, keys and recordings.

VoiceDash is a one-person project, so there's no promised response time and no reward.

## Supported versions

Only the newest release gets fixes. There's no long-term version.

## What to expect of VoiceDash

[docs/threat-model.md](docs/threat-model.md) says what VoiceDash protects against and what it doesn't. A way around one of
the protections listed there is a security problem worth reporting, for example:

- a voice, a web page or a model's answer that gets something approved without a click
- typing that reaches a terminal, a password box or a program running as administrator
- something a policy forbids that still works
- a secret, or a page from a blocked site, that is sent to Claude although the rules should have caught it
- a download or an update that's used although its hash is wrong
