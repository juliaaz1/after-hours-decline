<h1 align="center">🌙 after-hours-decline</h1>

<p align="center">
  <img alt="Works with Outlook and Microsoft 365" src="https://img.shields.io/badge/works%20with-Outlook%20%2F%20Microsoft%20365-0F6CBD?style=for-the-badge">
  <img alt="Runs as a background service" src="https://img.shields.io/badge/runs%20as-background%20service-107C10?style=for-the-badge">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-0F548C?style=for-the-badge">
  <img alt="MIT licence" src="https://img.shields.io/badge/licence-MIT-3A96DD?style=for-the-badge">
</p>

<p align="center"><b>A small background service that declines Outlook meeting invites outside your working hours,<br>with a friendly note to the organizer.</b></p>

---

## The problem

You set your working hours in Outlook, and people send you invites for 7 AM, 8 PM and Saturday anyway. Outlook shows them as outside your hours, but it never answers for you, so they sit in your calendar as unanswered invites until you decline each one by hand.

Outlook's own options don't cover it ([1](https://learn.microsoft.com/en-us/answers/questions/4513673/how-to-auto-respond-auto-decline-meetings-outside), [2](https://learn.microsoft.com/en-us/answers/questions/219212/auto-decline-meeting-occurences-for-recurring-meet)):

| Workaround | What goes wrong |
|---|---|
| Automatic replies with "decline new invitations" | Works only for one date range you set by hand, so every evening and weekend needs its own |
| Busy placeholder events plus auto-accept and auto-decline | You also auto-accept every other invite |
| Declining a recurring invite yourself | Outlook declines the whole series, when only Fridays fall on your day off |
| Inbox rules or Power Automate | Can't tell whether a meeting is inside your working hours, or answer one occurrence of a series |

## What this does

> [!NOTE]
> **This is a background service with a settings window.** You set it up once in the window or in a text file, and it answers out-of-hours invites on its own.

Every few minutes it:

- reads the working hours you already set in Outlook (days, start, end and time zone), so there is nothing to set up twice
- counts any unavailable hours you add in the app, such as a lunch break, a late start or an early Friday, as time outside your working hours (nothing is written to Outlook)
- looks at the meeting invites you haven't answered yet
- declines the ones that fall completely outside your working hours, with an optional short note to the organizer
- for a recurring series, answers only the occurrences outside your hours and leaves the rest for you

You choose how strict it is:

```yaml
action: decline          # or tentative
partlyOutside: ignore    # a meeting from 4:30 to 5:30 when you finish at 5: ignore, tentative or decline
message: "Thanks for the invite. This is outside my working hours, so I can't make it. Could we find a time during my working day?"
allow:
  organizers: [manager@example.com]
  domains: [example.com]
  titleContains: [Board]
```

Invites from people, domains or with words on the `allow` list are never touched.

The settings window shows the working hours it read from Outlook and lets you choose the answer and the message:

<p align="center">
  <img src="assets/settings-answers.png" alt="The Answers page of the settings window: working hours Monday to Friday, 9:00 AM to 5:00 PM, with three example invites, a choice of Decline or Answer tentative for invites outside your hours, a choice for invites partly outside them, and the message to the organizer." width="92%">
</p>

The Preview page lists what the next check would answer and sends nothing:

<p align="center">
  <img src="assets/settings-preview.png" alt="The Preview page: four sample invites with what the next check would do for each (wait, decline the series, leave alone, decline) and why." width="92%">
</p>

The screenshots use made-up sample data.

## Safe by design

- **Starts fresh.** The first time it runs, it leaves your existing unanswered invites alone and only handles invites that arrive after that. You can turn this off with `handleExistingInvites: true`.
- **Preview first.** `dry-run` lists what it would decline and sends nothing. Run it before you start the service and check the times against your working hours: Microsoft notes that working hours set in new Outlook or Outlook on the web may not reach the service yet.
- **A brake on mistakes.** If a single run would answer more than 20 invites (you can change the number), it answers none and tells you why.
- **Only invites waiting on you.** It never touches meetings you organized, invites you already answered, invites that ask for no reply, or meetings that have already started. If an organizer moves a meeting you accepted, Outlook marks it unanswered again, so the new time is checked like a new invite.
- **Stops when unsure.** If it can't read your calendar or working hours, it skips that run.

## Privacy

- It reads your calendar and working hours through Microsoft Graph with your own sign-in.
- It stores your sign-in on your computer, protected by Windows, the macOS Keychain or the Linux keyring. Where the system can't protect it, such as in Docker, an encryption key does.
- It also stores your settings, the time it first ran with the ID of the signed-in account, a lock file, a status file and a log file.
- The status file and the log hold counts, dates and the working hours it read, never meeting titles, names or email addresses.

See [docs/PRIVACY.md](docs/PRIVACY.md) for what it reads, sends and stores.

## Getting started

Most people can do everything in the settings window.

1. Download it from the [Releases page](https://github.com/juliaaz1/after-hours-decline/releases) for Windows, a Mac with Apple silicon or Linux (or build it from source), and unpack it. See Which download below.
2. Open the settings window. On Windows, double-click `after-hours-decline.exe`. On any system, run `after-hours-decline settings` in the program's folder.
3. Register your own Microsoft Entra app, enter its application ID under Account, Connection, and save.
4. Sign in under Account, check the Answers and Preview pages, then turn on Run in the background under General.

A server, Docker or a terminal works without the window: copy `settings.example.yaml` to `settings.yaml`, sign in with `sign-in`, try `dry-run`, then start `run`.

While the service runs, an icon in the Windows notification area or the macOS menu bar shows it. Click it to open settings. Right-click it for its status, Check now and Stop. A small dot on the icon means something needs attention, and the menu says what. Linux has no icon.

The full steps, including the settings window, Docker and running it in the background, are in [docs/SETUP.md](docs/SETUP.md).

## Which download

Each release has a standalone download and a smaller one that needs the .NET 10 runtime or a later one, which you can get from [Microsoft's .NET download page](https://dotnet.microsoft.com/download/dotnet/10.0).

| Download | Program size | Needs |
|---|---|---|
| Windows, `win-x64` | about 13 MB | nothing else |
| Windows, `win-x64-needs-dotnet10` | about 6 MB | .NET 10 runtime or later |
| Mac with Apple silicon, `osx-arm64` | about 14 MB | nothing else |
| Linux, `linux-x64` | about 15 MB | nothing else |

The `needs-dotnet10` downloads for macOS and Linux are smaller too. The sizes are for the program file after you unpack it.

## Companion project

[calendar-padding](https://github.com/juliaaz1/calendar-padding) adds travel, prep and wrap-up time around your Outlook events, shows your personal calendars as busy at work, and can close a day once it has enough meetings. The two run side by side.

## Common questions

**Can Outlook automatically decline meetings outside my working hours?**
Outlook marks those invites as outside your working hours but never answers them. after-hours-decline reads the working hours you set in Outlook and declines invites outside them, or accepts them as tentative, with a short note to the organizer.

**How do I decline only some occurrences of a recurring meeting?**
after-hours-decline answers each occurrence outside your working hours on its own and leaves the others for you. A series that falls completely outside your working hours gets one decline for the whole series, so the organizer gets one email.

**Does it work with Teams meetings, new Outlook and Outlook on the web?**
Yes. Teams meetings are calendar invites, and the service works on your calendar through Microsoft Graph, so the Outlook app you use doesn't matter. Set your working hours in classic Outlook for Windows, because Microsoft Graph can't read working hours set in new Outlook or Outlook on the web yet.

**Does it work with a personal Outlook.com account?**
Yes. It works with work and school accounts and with Outlook.com. See [docs/SETUP.md](docs/SETUP.md) for the one setting an Outlook.com account needs.

**Can I block time my company's Outlook hours don't show?**
Yes. Add unavailable hours on the Answers page of the settings window, or an `unavailable` list in `settings.yaml`. An invite in that time is handled like one outside your working hours. Your Outlook calendar and working hours stay as they are. See [docs/SETUP.md](docs/SETUP.md#unavailable-hours).

**Can I keep meetings from my manager or my own company?**
Yes. Put their email address, their domain or a word from the meeting title in the `allow` list, and the service never answers those invites.

**Do I need Power Automate or admin rights?**
You don't need Power Automate. The service signs in with a Microsoft Entra app that you or your IT team register. A work account may need an administrator to approve that app once.

## Why this exists

People have asked Microsoft for this for years, and the answers on Microsoft Q&A are still workarounds. This is a small service that does the one job well.

**Enjoy it, and if you can make it better, please do.** Issues and pull requests are welcome.

## Licence

[MIT](LICENSE). Use it, change it, share it.

<sub>Not affiliated with Microsoft. Outlook and Microsoft 365 are trademarks of Microsoft Corporation.</sub>
