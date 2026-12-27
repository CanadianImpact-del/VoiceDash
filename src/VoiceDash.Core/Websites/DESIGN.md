# Website design template

Use this with Claude Code before any code is written. Claude asks the questions, fills this in, and turns it into small tasks for a coding model.

**To use it now, without VoiceDash:** copy it into an empty project folder as `DESIGN.md`, open Claude Code there in plan mode and say:

> Read DESIGN.md. Interview me one question at a time, then fill it in. Do not write any website code. When I approve the design, write the
> shared contracts, the acceptance tests, and small task files in plan/tasks. Each task may change at most three files and must name the tests
> that prove it works. Every requirement below needs a task and a check.

## 1. Project

- **Name and purpose:**
- **Who it is for, and what they need to do:**
- **Must have:**
- **Nice to have:**
- **Not included:**
- **Finished means:**

## 2. Pages and design

| Page | Who can see it | Purpose | Main action | Empty, loading and error states |
|---|---|---|---|---|
| | | | | |

- **Style:** three words, plus sites the owner likes and why
- **Design tokens:** colors, fonts, type sizes, spacing, corners and shadows
- **Layouts:** 375 px phone, 768 px tablet and 1280 px desktop
- **Content:** who writes it, and which images the owner has the right to use

## 3. Architecture

- **Static or server, and why:**
- **Stack, with exact versions:**
- **Hosting and expected cost:**
- **Allowed packages, with a reason for each:**
- **Outside services, and what data each receives:**

| Data | Personal or sensitive? | Why it is needed | Who can see it | Kept for | How it is deleted |
|---|---|---|---|---|---|
| | | | | | |

**Contracts to write first:** shared types, database schema, API requests and responses, error format, roles and permissions.

## 4. Threats

- What would someone want to steal, change or break?
- Where does untrusted input come in: forms, URLs, uploads, cookies, webhooks and outside APIs?
- What is the worst a signed-out visitor could do? A signed-in user? Someone with a stolen account?

## 5. Security requirements

Grouped by the OWASP Top 10:2025. Mark each one **applies** or **not needed, because ...**. The IDs belong to this template. Map them to current OWASP
ASVS requirements separately, and don't guess the numbers.

| ID | Requirement | How it is checked |
|---|---|---|
| **A01 Broken access control** | | |
| ACCESS-01 | Every server route denies access unless a rule allows it | Test every route signed out and as each role |
| ACCESS-02 | Users can't open or change another user's records by changing an ID | Two-user tests on every record type |
| ACCESS-03 | Actions that change data are protected from cross-site requests | Cross-origin request tests |
| ACCESS-04 | The server fetches only approved outside addresses | Tests with internal and redirecting addresses |
| **A02 Security misconfiguration** | | |
| CONFIG-01 | Content Security Policy, HSTS, no-sniff, referrer and framing headers are set | Header test, ZAP baseline |
| CONFIG-02 | No debug pages, default accounts, directory listings or source maps in production | Production build test |
| CONFIG-03 | Cross-origin access names exact sites and never uses a wildcard with credentials | CORS tests |
| **A03 Software supply chain** | | |
| SUPPLY-01 | Exact versions, a lock file and only approved packages | Locked install, allow-list |
| SUPPLY-02 | No known high or critical vulnerabilities | Dependency scan |
| **A04 Cryptographic failures** | | |
| CRYPTO-01 | HTTPS everywhere. Cookies are Secure, HttpOnly and SameSite | Cookie and redirect tests |
| CRYPTO-02 | Passwords use Argon2id or another current, slow password hash from a maintained library | Code review, unit test |
| CRYPTO-03 | No secrets in code, logs, the browser bundle or Git history | Secret scan, bundle search |
| **A05 Injection** | | |
| INPUT-01 | The server checks the type, length and format of all input | Bad-input tests on every endpoint |
| INPUT-02 | Database access uses parameters only | Semgrep, injection tests |
| INPUT-03 | Output is escaped. Raw HTML is not used, or is cleaned by a maintained library | Semgrep, script injection tests |
| UPLOAD-01 | Uploads are limited by size and real file type, renamed, and stored where they can't run | Upload tests |
| **A06 Insecure design** | | |
| DESIGN-01 | Sign-in, forms and costly actions have rate limits | Repeated request tests |
| DESIGN-02 | Prices, roles and totals are always worked out on the server | Tampered request tests |
| **A07 Authentication failures** | | |
| AUTH-01 | Use a maintained sign-in library or provider, not custom code | Design review |
| AUTH-02 | Wrong email and wrong password give the same message. Repeated failures slow down or lock | Sign-in tests |
| AUTH-03 | Sessions change at sign-in, expire, and end on the server at sign-out | Session tests |
| AUTH-04 | Password reset links are random, used once and short-lived | Reset tests |
| **A08 Software and data integrity** | | |
| INTEGRITY-01 | Webhooks and updates have their signatures checked | Bad signature tests |
| INTEGRITY-02 | Third-party scripts are avoided, or self-hosted or pinned | Page scan |
| **A09 Logging and alerting** | | |
| LOG-01 | Log sign-ins, failures, permission denials and admin actions, never passwords, tokens or full personal data | Log tests |
| LOG-02 | Someone is alerted to repeated failures and server errors | Manual test |
| **A10 Exceptional conditions** | | |
| ERROR-01 | Errors show a plain message and never a stack trace | Forced error tests |
| ERROR-02 | When a check fails or times out, access is denied and partial changes are undone | Failure tests |

**Privacy:** collect only what is needed, publish a clear privacy notice, ask before non-essential cookies, and let people see and delete their
data. For Canadian users, check PIPEDA and any provincial law, such as Quebec's Law 25, with someone qualified before launch.

**Payments:** use a hosted checkout. Card numbers must never reach this site.

## 6. Quality requirements

| ID | Requirement | How it is checked |
|---|---|---|
| QA-01 | Every must-have feature has a test for success and for failure | Coverage table in section 7 |
| QA-02 | The main user journeys work in Chromium, Firefox and WebKit | Playwright |
| QA-03 | WCAG 2.2 AA: keyboard use, focus, contrast, labels and zoom | Automated scan, then a manual keyboard and screen reader check |
| QA-04 | No sideways scrolling or overlap at the three layout sizes | Playwright screenshots |
| QA-05 | Largest content appears within 2.5 s, layout shift stays under 0.1 and interactions respond within 200 ms | Lighthouse before launch, real visits after |
| QA-06 | Works with slow connections, failed requests, double clicks and the back button | End-to-end tests |
| QA-07 | Page titles, descriptions, headings, sitemap and link previews are right | Automated page test |
| QA-08 | Backups can be restored, and the last release can be brought back | Practice run before launch |

## 7. Coverage

No building starts while a row is incomplete.

| Feature or requirement ID | Task | Test or check | Result |
|---|---|---|---|
| | | | |

## 8. Order of work

1. Project setup, checks and an empty page that passes them all
2. Contracts, database and design tokens
3. Layout and shared components
4. Sign-in and permissions, if needed, reviewed by Claude or a person
5. One complete feature from page to database
6. The other features, one small task at a time
7. Error states, accessibility and performance
8. Full scan, manual checklist and launch

## 9. Before launch, a person checks

- [ ] Try the main journeys on a real phone
- [ ] Try to reach another user's data
- [ ] Use the site with only a keyboard
- [ ] Read every page, email and error message
- [ ] Restore a backup and undo a release
- [ ] Confirm that production secrets differ from test ones
- [ ] Review every accepted security finding
- [ ] For sites handling payments, health data or many users, get an independent security test

Passing these checks lowers risk. It doesn't prove that the site is secure.
