# Setup

## What it does

after-hours-decline is a background service. Every few minutes it reads your Outlook working hours and your unanswered meeting invites. It declines (or marks tentative) the ones that fall outside your working hours, with an optional note to the organizer.

Example: your working hours are Monday to Friday, 9:00 to 17:00. Someone invites you to a meeting on Saturday at 10:00. The service declines it and sends your note.

Example: your hours end at 17:00 and an invite runs from 16:30 to 17:30. By default the service leaves it alone. Set `partlyOutside` to `tentative` or `decline` to answer it.

Example: a weekly meeting is at 7:00 every Tuesday, before your hours start. Every meeting in the series is outside your hours, so the organizer gets one decline for the whole series. See [Recurring series](#recurring-series).

## Setup

1. Get the program. Download the file for your system from the [Releases page](https://github.com/juliaaz1/after-hours-decline/releases) and unpack it: `win-x64` for Windows, `osx-arm64` for a Mac with Apple silicon, `linux-x64` for Linux. You get a folder named `after-hours-decline` with the program (`after-hours-decline.exe` on Windows, `after-hours-decline` on macOS and Linux), `settings.example.yaml` and the licence. Nothing else needs to be installed. There is no download for a Mac with an Intel processor. Build the program from source for it with `-r osx-x64`.

   - Windows: before you unzip it, right-click the zip, choose Properties and tick Unblock.
   - macOS: if macOS says it can't verify the developer, run `xattr -d com.apple.quarantine after-hours-decline` in that folder. The program isn't signed by Apple.

   To check that a download is the one GitHub built, see [Checking a download](#checking-a-download).

   To build it from source instead, install git and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Then get the code and build the program:

   ```
   git clone https://github.com/juliaaz1/after-hours-decline
   cd after-hours-decline
   dotnet publish src/AfterHoursDecline -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:DebugType=none -o out/after-hours-decline
   ```

   Use `-r osx-arm64` for a Mac with Apple silicon, `-r osx-x64` for a Mac with an Intel processor or `-r linux-x64` for Linux. The program is written to `out/after-hours-decline`: `after-hours-decline.exe` on Windows, `after-hours-decline` on macOS and Linux. Copy `settings.example.yaml` into that folder.

   Open a terminal in the program's folder and run every command in this guide from there. The program looks for `./settings.yaml` and keeps its files in `./data`, and both paths start from the folder you run it in. PowerShell, macOS and Linux don't run a program from the current folder by its name alone. Type `.\after-hours-decline` in PowerShell and `./after-hours-decline` on macOS and Linux.

2. Set environment variables.

   | Name | Meaning |
   |---|---|
   | `AHD_ENCRYPTION_KEY` | Required. Base64 text for 32 bytes. Encrypts the saved sign-in. |
   | `AHD_MS_CLIENT_ID` | Required. The application (client) ID of your Entra app. |
   | `AHD_MS_TENANT` | Optional. Your work tenant ID or domain. Default `organizations` (any work or school account). Use `consumers` for an Outlook.com account. An app that accepts accounts from one tenant only needs the tenant ID or domain here. |
   | `AHD_SETTINGS` | Optional. Path to the settings file. Default `./settings.yaml`. |
   | `AHD_DATA_DIR` | Optional. Folder for the encrypted sign-in file, the first-run time and the lock file. Default `./data`. |

   A blank `AHD_MS_TENANT`, `AHD_SETTINGS` or `AHD_DATA_DIR` counts as unset.

   To set a variable for the current terminal:

   - PowerShell: `$env:AHD_MS_CLIENT_ID = "<id>"`
   - macOS and Linux: `export AHD_MS_CLIENT_ID=<id>`

   To keep a variable for new terminals on Windows, run `[Environment]::SetEnvironmentVariable('AHD_MS_CLIENT_ID', '<id>', 'User')` and open a new terminal. On macOS and Linux, add the `export` lines to your shell profile (`~/.zshrc` on macOS, `~/.bashrc` on most Linux systems). For a service, set the variables in the service definition. See [Running it](#running-it).

   Create the encryption key once. In PowerShell, these lines create the key, save it as a user environment variable, set it for the current terminal and print it. They work in Windows PowerShell 5.1 and in PowerShell 7:

   ```
   $b = New-Object byte[] 32; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); $key = [Convert]::ToBase64String($b)
   [Environment]::SetEnvironmentVariable('AHD_ENCRYPTION_KEY', $key, 'User')
   $env:AHD_ENCRYPTION_KEY = $key
   $key
   ```

   On macOS and Linux, create the key with openssl, then set the printed key with `export AHD_ENCRYPTION_KEY=<key>`:

   ```
   openssl rand -base64 32
   ```

   Keep a copy of the key in a safe place, such as a password manager. The key is a secret: anyone who has it and a copy of the data folder can use your saved sign-in. If you change the key, the saved sign-in can't be read and you have to sign in again.

3. Register your own app in Microsoft Entra, or get the client ID of an app your IT team registered. See [Connecting Outlook](#connecting-outlook-and-microsoft-365).

4. Set your working hours in classic Outlook for Windows (File > Options > Calendar > Work time): the days, the start and end times and the time zone. The service reads them from there.

   Microsoft's Graph documentation notes that working hours set in new Outlook or Outlook on the web aren't currently supported. Graph also gives one start time and one end time for all your working days, so different hours on different days aren't supported.

   Before you use `run`, check what the service reads. The first line `dry-run` prints shows it, for example `Working hours: Mon, Tue, Wed, Thu, Fri 09:00-17:00 Europe/London`. Compare the days, times and time zone with what you expect. Every run also logs that line.

   If Outlook has a custom time zone for your working hours, the service logs a message that the zone isn't recognised and answers nothing. Pick a standard time zone in your Outlook working hours. The same happens if no working days are set: the message asks you to set your working hours in Outlook. With `run`, the service keeps running, logs the message and tries again at each poll. With `once` or `dry-run`, it exits with code 1.

5. Copy `settings.example.yaml` to `settings.yaml` (`Copy-Item settings.example.yaml settings.yaml` in PowerShell, `cp settings.example.yaml settings.yaml` on macOS and Linux) and edit it. The main choices are `action` (decline or tentative), `partlyOutside` (what to do with a meeting that is partly outside your hours) and `message`. Every setting is listed in the [Settings reference](#settings-reference).

   The settings are read when the program starts. After you change `settings.yaml`, restart `run`.

   If the settings file has a problem, the program prints each problem and exits with code 2. A YAML error names the line and column. So does a key the program doesn't know, which is reported as `Unknown setting '<key>'`, and a key listed twice in the same section. A key with no value, such as `message:` with nothing after it, is an error too. To use the default, leave the key out.

6. Sign in:

   ```
   .\after-hours-decline sign-in     # PowerShell
   ./after-hours-decline sign-in     # macOS and Linux
   ```

   Run it in a normal terminal window so the browser can open and you can see the progress. When it finishes, it prints `Signed in as <account>.` The sign-in is saved, encrypted, in the data folder. See [Where to sign in](#where-to-sign-in).

7. Preview what it would answer. Nothing is sent:

   ```
   .\after-hours-decline dry-run     # PowerShell
   ./after-hours-decline dry-run     # macOS and Linux
   ```

   The first line shows the working hours the service read (see step 4). Each line after it shows the action and the start time in your Outlook working-hours time zone, such as `decline 2026-03-14 10:00`. An all-day invite shows its first day, such as `decline 2026-03-14 all day`. A recurring series that gets one answer for the whole series shows as one line with the time of its next meeting, such as `decline series 2026-03-16 07:00`. See [Recurring series](#recurring-series). It never prints the title of a meeting.

   Before the first real run, the invites you already have are held back by the first run (see [First run](#first-run)). `dry-run` still lists the ones it would answer, as `held` lines such as `held decline 2026-03-14 10:00` or `held decline series 2026-03-16 07:00`, so you can check them against your working hours. A real run leaves them alone.

8. Answer once, or keep running:

   ```
   .\after-hours-decline once     # PowerShell
   .\after-hours-decline run      # PowerShell
   ./after-hours-decline once     # macOS and Linux
   ./after-hours-decline run      # macOS and Linux
   ```

   `run` keeps running until you press Ctrl+C. To start it at boot, see [Running it](#running-it).

Commands (type each one after the program name, for example `./after-hours-decline once`):

| Command | What it does |
|---|---|
| `run` | Checks every poll interval until stopped. |
| `once` | Checks one time and answers. |
| `dry-run` | Prints the answers a run would send and sends nothing. |
| `sign-in [--device-code]` | Signs in and saves the token. |
| `--help` | Prints the usage. Running the program with no command does the same. |

Each command takes no other arguments. The only exception is `--device-code` after `sign-in`. An unknown command or any other argument prints the usage and exits with code 1.

Ctrl+C and SIGTERM stop the program. If that happens while it is answering, it logs how many invites it answered before it stopped.

Exit codes:

| Code | When |
|---|---|
| 0 | The command finished. `run` and `sign-in` also return 0 when stopped with Ctrl+C or SIGTERM. No command or `--help` prints the usage and returns 0. |
| 1 | The command failed: an unknown command or an extra argument, a `once` or `dry-run` run that answered nothing because of a problem (see [If it stops](#if-it-stops)), an answer that failed during `once`, a failed sign-in, another copy of `run` or `once` already running with the same data folder, `sign-in` while `run` or `once` is running with the same data folder, a `first-run.txt` that can't be read, or any other error. `once` and `dry-run` also return 1 when stopped with Ctrl+C or SIGTERM. |
| 2 | A settings problem found before the command starts: `AHD_MS_CLIENT_ID` or `AHD_ENCRYPTION_KEY` is missing or invalid, for every command including `sign-in`. For `run`, `once` and `dry-run`, also a settings file that can't be read or has an error. The message says which. |

`sign-in` doesn't read the settings file. While `run` is running, a failed or skipped run doesn't end the program. It logs the problem and tries again at the next poll.

## Connecting Outlook and Microsoft 365

The project ships no app registration. Register your own app with the steps below, or use one your IT team registered for everyone (see [For IT teams](#for-it-teams)). The app needs no client secret. The steps below make an app that accepts personal Microsoft accounts (Outlook.com) as well as work and school accounts.

1. In the Microsoft Entra admin center, go to App registrations and create a new registration. Under supported account types, choose "Any Entra ID Tenant + Personal Microsoft accounts" (older screens say "Accounts in any organizational directory and personal Microsoft accounts"). Then the same app works for a work account and for an Outlook.com account.
2. Under Authentication, add a platform "Mobile and desktop applications" with the redirect URI `http://localhost`.
3. If you will sign in with `--device-code`, turn on "Allow public client flows" on the same page. Browser sign-in works without it.
4. Under API permissions, add the delegated Microsoft Graph permissions `Calendars.ReadWrite` and `MailboxSettings.Read`.
5. Copy the application (client) ID into `AHD_MS_CLIENT_ID`.

If you change the account type after registering and Entra says "requestedAccessTokenVersion is invalid", open the app's Manifest, set `requestedAccessTokenVersion` (under `api`) to `2`, save, then change the account type.

Leave `AHD_MS_TENANT` unset to use the default `organizations`, which accepts any work or school account, or set it to your tenant ID or domain. An app registered for one tenant only ("Accounts in this organizational directory only") needs `AHD_MS_TENANT` set to that tenant's ID or domain. With the default `organizations`, sign-in to such an app fails with error AADSTS50194.

For an Outlook.com account, set `AHD_MS_TENANT` to `consumers` before you run `sign-in`.

A work or school account may need admin approval, depending on whether your tenant lets users approve apps themselves. If sign-in says "Need admin approval", someone with the Global Administrator, Application Administrator or Cloud Application Administrator role approves the app once. In the Entra admin center they go to App registrations > All applications > your app > API permissions and choose `Grant admin consent for <your organization>`. When the app is registered in another tenant, such as your own test tenant, it isn't listed there. An administrator of the work tenant then opens `https://login.microsoftonline.com/<tenant-id>/adminconsent?client_id=<client-id>` instead, with the work tenant's ID and the app's client ID. Being an administrator of your own computer is not enough.

### Where to sign in

Run `sign-in` in a normal terminal window so the browser can open and you can see the progress. You can sign in on any machine with a browser, then copy the encrypted token file `tokens-owner.bin` from its data folder to the data folder where the service runs, for example the Docker `/data` volume. Set the same `AHD_ENCRYPTION_KEY`, `AHD_MS_CLIENT_ID` and `AHD_MS_TENANT` on both machines.

For a machine without a browser, run `./after-hours-decline sign-in --device-code` (`.\after-hours-decline sign-in --device-code` in PowerShell) and follow the printed message. Some tenants block device code sign-in. If yours does, sign in on another machine and copy the file.

If sign-in fails, the log line `Command failed:` names the error. For a Microsoft sign-in error it gives the MSAL error code and the AADSTS number, such as `AADSTS50194`. Search Microsoft's documentation for that number.

If the sign-in expires, the service logs `The sign-in has expired. Run: sign-in`. Without a saved sign-in, it logs `No cached sign-in. Run: sign-in`. If `tokens-owner.bin` can't be decrypted with `AHD_ENCRYPTION_KEY`, for example after the key changed, the service logs a warning and treats the sign-in as missing. Run `sign-in` again in each case.

To switch to a different account, stop the service, run `sign-in` again and sign in with the other account. The new account replaces the old one in `tokens-owner.bin`. Answers already sent from the old account stay. `sign-in` also deletes `first-run.txt` when the account changed or there was no saved sign-in, so the new account starts like a first run and invites it already has are left alone. It then prints `The first-run time was reset because the account changed or there was no saved sign-in.` If you copy a `tokens-owner.bin` for a different account into the data folder instead, the next real run finds that `first-run.txt` belongs to another account and records a new first-run time. See [First run](#first-run).

`sign-in` takes the lock file `run.lock` while it runs. If `run` or `once` is running with the same data folder, `sign-in` logs that another copy is already running and exits with code 1. Stop the service first, then run `sign-in` again.

## How it behaves

### First run

By default only invites created after the first real run are handled. The first `once` or `run` saves the time, in UTC, in `first-run.txt` in the data folder, and older invites are left alone. It saves the time from Microsoft's reply when it reads your working hours, or the computer clock when the reply has no time. A first real run that can't read your working hours, or finds the computer clock off (see [Clock check](#clock-check)), doesn't save the time. The next run tries again.

`first-run.txt` also holds the ID of the signed-in account. Each real run compares it with the account it is signed in with. When the file is for another account, or has no account because an older version wrote it, the run deletes it, records a new first-run time and logs `The saved first-run time was for another account or had no account, so the first-run time was reset to now`. Invites created before that new time are left alone. `dry-run` doesn't change the file. In that case it holds every invite created before now and logs that the first-run time is reset on the next real run.

`dry-run` doesn't start that clock. Before the first real run, it lists the invites you already have that would be answered if they were handled, marked `held`, such as `held decline 2026-03-14 10:00`, `held decline 2026-03-14 all day` or `held decline series 2026-03-16 07:00`. Times are in your Outlook working-hours time zone. Check them against your working hours. A real run never answers held invites, and they don't count toward the response cap. After the first real run, `held` lines show invites created before it.

Set `handleExistingInvites: true` to handle older invites too. In that mode the service doesn't write the marker.

If `first-run.txt` can't be read, delete it. The next real run records a new time. Signing in with a different account also resets it, and so does a real run with an account other than the one in the file. See [Where to sign in](#where-to-sign-in).

### The response cap

`maxResponsesPerRun` (default 20) limits how many answers a single run can send, so one run can't send a large burst of answers. Every answer counts. One answer for a whole recurring series counts as one. The cap doesn't check that your working hours are right. The `dry-run` check in [Setup](#setup) step 4 does that. If one run would send more answers than the cap, it sends none, logs `This run would send <N> answers, more than maxResponsesPerRun (<max>), so it sent none.` and exits with code 1 for `once` and `dry-run`. `dry-run` still prints the list. In `run` it tries again on the next poll.

When this happens:

1. Run `dry-run` and look at the `Working hours:` line and the list.
2. If the hours or times are wrong, fix your working hours in Outlook.
3. If the list is what you expect, raise `maxResponsesPerRun` in `settings.yaml` (up to 500), or let it answer in smaller batches by lowering `horizonDays`.

### Recurring series

The service looks at each meeting of a series in the next `horizonDays`. When a series has meetings to answer there, the service also reads the series and all its meetings from now to one year ahead. It reads the full year even when the series ends sooner, so a meeting moved past the series' end date is read too. A year covers a full round of daylight saving changes. The organizer gets one answer for the whole series when all of these are true:

- the series and every meeting of it in that year are unanswered, not cancelled and readable,
- every meeting in that year gets the same answer (all decline or all tentative),
- no meeting in that year is in progress,
- all of them were created before the first-run time, or all after it.

The answer is the same decline or tentative and the same message as for a single invite. In all other cases, each meeting outside your hours in the next 7 days, or the next `horizonDays` if that is shorter, is answered on its own, and meetings inside your hours are left for you. Later meetings are answered by later runs, as they come within 7 days. An answer for the whole series counts as one answer toward `maxResponsesPerRun`, and each answer to a single meeting counts as one too.

Some series get an answer for each meeting for this reason. Example: your hours are 9:00 to 17:00 in London and the organizer's meeting is at 12:00 in New York. That is 17:00 in London for most of the year. For two weeks in March the US clocks change before the UK clocks, and the meeting is at 16:00 in London, inside your hours. A meeting moved into your hours later in the year, or one you already answered, has the same effect.

If reading the series fails, the service logs a warning and answers its meetings one by one.

If one meeting of a series in the next `horizonDays` is in progress, the series waits for a run after that meeting ends.

> [!WARNING]
> An answer for the whole series covers every meeting in it, including meetings more than a year ahead. Check series lines in `dry-run` before the first real run.

`dry-run` shows a series that gets one answer as one line with the time of its next meeting, such as `decline series 2026-12-08 07:00`. A series created before the first run shows as `held decline series 2026-12-08 07:00`.

### Before each answer

Before it answers an invite, the service reads it again. If the invite was answered, moved, cancelled or changed to or from all-day since the run read it, the service leaves it alone and logs `An invite changed since it was read (answered, moved or cancelled), so it was left alone`. For a series, it reads the series again and leaves it alone if it was answered, cancelled or changed in any way, such as moved, since the run read it. It compares the series' `changeKey`, which Microsoft updates whenever the series changes.

An invite that no longer exists when the service answers it is left alone too, and the log says it was gone. It doesn't count as a failure. The service treats an invite as gone only when Microsoft answers with status 404 and the error code `ErrorItemNotFound`. Any other error counts as a failed answer. That includes another not-found error, and `ErrorItemNotFound` with a status other than 404.

Each run ends with a log line such as `Run finished: 3 declined, 0 tentative, 1 left alone, dry run False`. A series that gets one answer counts once.

If an answer fails, the service logs a warning and tries that invite again on the next poll. `once` then exits with code 1.

### Clock check

Each run compares the computer clock with the time in Microsoft's reply when it reads your working hours. When they differ by more than 5 minutes, the run answers nothing and logs `The computer clock is off by <N> minutes from Microsoft's clock, so this run answered nothing.` `once` and `dry-run` exit with code 1. On a first real run, `first-run.txt` isn't created then. Set the computer clock right and run again. When Microsoft's reply has no `Date` header, the run skips the clock check and logs `Microsoft's reply had no Date header, so the clock check was skipped`.

### The message

The `message` goes with every answer the service sends, a decline and a tentative alike. Write a message that fits both, for example: "Thanks for the invite. This is outside my working hours. Could we find a time during my working day?"

### The allow list

- `organizers` matches the whole organizer address, ignoring case.
- `domains` matches the whole part after the `@`, ignoring case. `example.com` doesn't match `sub.example.com`. List each subdomain separately.
- `titleContains` matches when the meeting subject contains the text, ignoring case.

Some organizers have an old Exchange address without `@`. `allow.organizers` and `allow.domains` can't match such an address. When either list is set, each run logs one warning with the number of invites to answer whose organizer has such an address. To keep those meetings, add a `titleContains` entry for them.

### What it never answers

- Meetings you organized.
- Invites you already answered. The service answers only invites whose response is "not responded". An event whose response is `none`, such as a webinar you added from an `.ics` file, is never answered.
- Invites that don't ask for a response.
- Invites with no organizer address.
- Cancelled invites.
- Meetings that have already started. An all-day event counts as started at the start of its first day in your working-hours time zone.
- All-day events that fall on a working day. An all-day event that covers several days and touches a working day is never answered, even with `partlyOutside: decline`. An all-day event whose days are all days off gets your `action`.
- Meetings inside your working hours, and meetings partly outside them while `partlyOutside` is `ignore`.
- Invites created before the first run, unless `handleExistingInvites` is `true`.
- Anything on your `allow` list.

If the organizer moves a meeting you had accepted, Outlook marks it unanswered again, so the service checks the new time like a new invite. The meeting keeps its original creation time, so one created before the first run stays skipped unless `handleExistingInvites` is `true`.

## Settings reference

This table lists every key in `settings.yaml`. Every key is optional. Leave a key out to use its default. A key with no value is an error.

| Key | Values | Default | Meaning |
|---|---|---|---|
| `horizonDays` | 1 to 365 | 60 | How many days ahead to look for invites. |
| `pollMinutes` | 1 to 60 | 5 | Minutes between checks in `run`. |
| `action` | `decline` or `tentative` | `decline` | The answer for an invite entirely outside your working hours. |
| `partlyOutside` | `ignore`, `tentative` or `decline` | `ignore` | What to do with an invite only partly outside your working hours. |
| `message` | text, up to 1000 characters | none | Sent to the organizer with every answer, decline or tentative. Leave it out to send no message. See [The message](#the-message). |
| `handleExistingInvites` | `true` or `false` | `false` | `false` leaves invites created before the first run alone. See [First run](#first-run). |
| `maxResponsesPerRun` | 1 to 500 | 20 | The most answers one run sends. One answer for a whole series counts as one. See [The response cap](#the-response-cap). |
| `allow.organizers` | list of email addresses | empty | Invites from these organizers are never answered. |
| `allow.domains` | list of domains | empty | Invites from organizers in these domains are never answered. An entry can't contain `@`. |
| `allow.titleContains` | list of text | empty | Invites whose subject contains one of these are never answered. |

`action` and `partlyOutside` ignore case. A list can't have an empty entry. How the `allow` lists match is described in [The allow list](#the-allow-list).

## Data and permissions

The service asks for these delegated Microsoft Graph permissions. Both act on behalf of the person who signed in.

| Permission | Why |
|---|---|
| `Calendars.ReadWrite` | To read your invites and to send the decline or tentative answers. |
| `MailboxSettings.Read` | To read your Outlook working hours. |

MSAL, the Microsoft sign-in library, also requests `openid`, `profile` and `offline_access`. They identify the account and let the sign-in be renewed without a browser.

Hosts it connects to:

- `login.microsoftonline.com` for sign-in
- `graph.microsoft.com` for your calendar and working hours

Sign-in also opens Microsoft's sign-in page in your browser.

What it reads:

- Your working hours from `/me/mailboxSettings/workingHours`: the days, the start time, the end time and the time zone. It also reads the time in Microsoft's reply for the [Clock check](#clock-check).
- The events in your calendar from now to `horizonDays` ahead, through `calendarView`. Microsoft Graph returns each event with its default fields, which include the body and the attendees. The service uses only `id`, `createdDateTime`, `subject`, the organizer's address, `start`, `end`, `isAllDay`, `isOrganizer`, `isCancelled`, `responseRequested`, `responseStatus`, `type` and `seriesMasterId`. The subject is used only to match `allow.titleContains`, and the organizer's address only to match `allow.organizers` and `allow.domains`.
- For a series with meetings to answer, the series' `start`, `end`, `changeKey`, `responseStatus` and `isCancelled`, and its meetings from now to one year ahead, through `/me/events/{id}/instances`. For those meetings it asks only for the fields listed above. See [Recurring series](#recurring-series).
- Before each answer, the invite's `responseStatus`, `start`, `end`, `isCancelled` and `isAllDay` again, or the series' `responseStatus`, `isCancelled` and `changeKey`. See [Before each answer](#before-each-answer).

What it stores on disk, all in the data folder:

- `tokens-owner.bin`: the sign-in, encrypted with AES-256-GCM using `AHD_ENCRYPTION_KEY`.
- `first-run.txt`: the time of the first real run, in UTC, and the ID of the signed-in account.
- `run.lock`: an empty file that `run`, `once` and `sign-in` hold open while they run.
- Short-lived temporary files ending in `.tmp`. The service writes `tokens-owner.bin` and `first-run.txt` to a temporary file first, flushes it to disk and then moves it into place.

On macOS and Linux, the data folder gets mode 0700 and the files get mode 0600. The service sets these modes when it creates them. It also sets them on an existing data folder when `run` or `once` starts, and on existing files when it opens them, if your user owns them. If a mode can't be set, for example on a read-only file system, the service goes on without it. On Windows, the files get the permissions of the folder they are in. The service keeps no event data, cache or log file on disk.

The encryption protects copies of the data folder, such as a backup. It doesn't protect the sign-in from other programs that run as the same user, because they can read `AHD_ENCRYPTION_KEY` and the data folder too.

What it sends: for each invite to answer, one decline or tentative answer with the `message` you set, if any, and `SendResponse` set to true, so the organizer gets the answer. For a series that gets one answer, the answer goes to the series. No other request from the service changes your mailbox.

Logs: the service writes its log to standard error. The log holds counts, the working hours line, times, the minutes of a clock difference, and error types and codes, such as a Graph status code or an MSAL error code with its AADSTS number. It never includes meeting titles, organizer names or addresses, or tokens. `dry-run` prints the working hours line and one line per answer, with the action and the time, to standard output. `sign-in` prints the account it signed in with.

## For IT teams

An IT team can register one app for everyone in the company tenant. Each person then sets `AHD_MS_CLIENT_ID` to that app's ID and skips the registration steps in [Connecting Outlook](#connecting-outlook-and-microsoft-365).

1. In the Microsoft Entra admin center, go to App registrations and create a new registration. A single tenant app ("Accounts in this organizational directory only") is enough for work accounts. With a single tenant app, each person sets `AHD_MS_TENANT` to the tenant ID or domain, because the default `organizations` sign-in fails with error AADSTS50194. Outlook.com accounts need an app that accepts personal Microsoft accounts.
2. Under Authentication, add the platform "Mobile and desktop applications" with the redirect URI `http://localhost`. The app is a public client and needs no client secret.
3. Turn on "Allow public client flows" only if people will sign in with `--device-code`.
4. Under API permissions, add the delegated Microsoft Graph permissions `Calendars.ReadWrite` and `MailboxSettings.Read` and nothing else.
5. Grant admin consent so people aren't asked for approval: API permissions > `Grant admin consent for <organization>`. When the app is registered in another tenant, an administrator of the company tenant opens `https://login.microsoftonline.com/<tenant-id>/adminconsent?client_id=<client-id>` instead.
6. Give people the application (client) ID and the tenant ID.

Each person creates their own `AHD_ENCRYPTION_KEY` and signs in with their own account. Each copy of the program answers only invites in the calendar of the account that signed in.

IT can build the program from source with the commands in [Setup](#setup), which use the release build options apart from the version number, or check a release download as described below.

### Checking a download

Releases after v0.1.0-preview include `SHA256SUMS.txt` and GitHub build provenance attestations. The download files are named `after-hours-decline-<tag>-<rid>.zip` for Windows and `after-hours-decline-<tag>-<rid>.tar.gz` for macOS and Linux. `<tag>` is the release tag and `<rid>` is `win-x64`, `osx-arm64` or `linux-x64`.

To check the attestation with the [GitHub CLI](https://cli.github.com/):

```
gh attestation verify after-hours-decline-<tag>-win-x64.zip --repo juliaaz1/after-hours-decline
```

Or compute the file's SHA-256 and compare it with the file's line in `SHA256SUMS.txt`. Upper or lower case doesn't matter.

- PowerShell: `Get-FileHash .\after-hours-decline-<tag>-win-x64.zip -Algorithm SHA256`
- macOS: `shasum -a 256 after-hours-decline-<tag>-osx-arm64.tar.gz`
- Linux: `sha256sum after-hours-decline-<tag>-linux-x64.tar.gz`

## Running it

It needs any always-on machine: a home server, a small cloud container or your own PC.

Only one copy of `run` or `once` runs at a time for each data folder. While one is running, it holds the lock file `run.lock` in the data folder. A second `run` or `once` with the same data folder logs that another copy is already running and exits with code 1. `sign-in` takes the lock too, so stop the service before you sign in again. `dry-run` doesn't take the lock, so you can preview while the service is running.

### Single executable

Run the program with `run` from its folder, with the environment variables set. To start it at boot, use your system's service tool. The examples below set the working folder to the program's folder, so the default `./settings.yaml` and `./data` are found there. You can also set `AHD_SETTINGS` and `AHD_DATA_DIR` to absolute paths. Without either, a service tool may start the program in another folder, for example `C:\Windows\System32` under Task Scheduler.

`AHD_ENCRYPTION_KEY` is a secret. Anyone who can read it and the data folder can use the saved sign-in. Make each file that holds it readable only by its owner.

#### Windows Task Scheduler

1. Set the environment variables as user variables for the account that will run the task (see step 2 of [Setup](#setup)). Run `sign-in` once as that account.
2. Open Task Scheduler and choose Create Task.
3. On the General tab, choose "Run whether user is logged on or not".
4. On the Triggers tab, add a trigger: "At startup" or "At log on".
5. On the Actions tab, add the action "Start a program". Program/script: the full path to `after-hours-decline.exe`. Add arguments: `run`. Start in: the program's folder, for example `C:\after-hours-decline`, without quotes.
6. On the Conditions tab, clear "Start the task only if the computer is on AC power". It is on by default.
7. On the Settings tab, clear "Stop the task if it runs longer than". It is on by default and stops the task after 3 days.
8. Choose OK and enter the account's password.

Task Scheduler doesn't keep the program's log, which goes to standard error. To read the log, end the task and run the program in a terminal. To keep the log in a file, use this action in step 5 instead. Program/script: `cmd.exe`. Add arguments: `/c after-hours-decline.exe run >> "C:\after-hours-decline\ahd.log" 2>&1`. Start in: the program's folder. The file grows by a few lines at each poll.

#### Linux (systemd)

Put the variables in `/etc/after-hours-decline.env`, one per line, and make the file readable only by root with `sudo chmod 600 /etc/after-hours-decline.env`. systemd reads the file before it starts the program. Add `AHD_MS_TENANT` if you need it.

```
AHD_ENCRYPTION_KEY=<key>
AHD_MS_CLIENT_ID=<id>
```

Create `/etc/systemd/system/after-hours-decline.service`. Change the paths and the user name to yours. The user must be able to read and write the data folder.

```
[Unit]
Description=after-hours-decline
Wants=network-online.target
After=network-online.target

[Service]
User=<user>
WorkingDirectory=/opt/after-hours-decline
EnvironmentFile=/etc/after-hours-decline.env
ExecStart=/opt/after-hours-decline/after-hours-decline run
Restart=on-failure

[Install]
WantedBy=multi-user.target
```

Start it and read its log:

```
sudo systemctl daemon-reload
sudo systemctl enable --now after-hours-decline
journalctl -u after-hours-decline
```

#### macOS (launchd)

Create `~/Library/LaunchAgents/local.after-hours-decline.plist`. Change the paths to yours. launchd starts the program when you log in.

```xml
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>Label</key>
  <string>local.after-hours-decline</string>
  <key>ProgramArguments</key>
  <array>
    <string>/Users/you/after-hours-decline/after-hours-decline</string>
    <string>run</string>
  </array>
  <key>WorkingDirectory</key>
  <string>/Users/you/after-hours-decline</string>
  <key>EnvironmentVariables</key>
  <dict>
    <key>AHD_ENCRYPTION_KEY</key>
    <string>your-key</string>
    <key>AHD_MS_CLIENT_ID</key>
    <string>your-client-id</string>
  </dict>
  <key>RunAtLoad</key>
  <true/>
  <key>StandardErrorPath</key>
  <string>/Users/you/after-hours-decline/after-hours-decline.log</string>
</dict>
</plist>
```

The file holds the key, so make it readable only by you and load it:

```
chmod 600 ~/Library/LaunchAgents/local.after-hours-decline.plist
launchctl bootstrap gui/$(id -u) ~/Library/LaunchAgents/local.after-hours-decline.plist
```

The log is written to the `StandardErrorPath` file.

### Docker

Put the variables in a file, one per line, in the same form as the systemd file above, for example `/path/to/after-hours-decline.env`. Make it readable only by you with `chmod 600 /path/to/after-hours-decline.env`. In the repository folder (see step 1 of [Setup](#setup)), build the image and start the container:

```
docker build -t after-hours-decline .
docker run -d --name after-hours-decline --restart unless-stopped \
  -v /path/to/data:/data \
  --env-file /path/to/after-hours-decline.env \
  after-hours-decline
```

In PowerShell, end lines with a backtick instead of `\`.

Pass the key with `--env-file`. A key typed after `-e` stays in your shell history. Anyone who can run `docker inspect` on the container can read its variables.

The `/data` volume holds your `settings.yaml` and the files the service writes: `tokens-owner.bin`, `first-run.txt` and `run.lock`. Sign in on a machine with a browser, then copy `tokens-owner.bin` into that folder. Or stop the service container and sign in with a device code in a container: `docker run --rm -it -v /path/to/data:/data --env-file /path/to/after-hours-decline.env after-hours-decline sign-in --device-code`.

On Linux, the data folder you mount must be writable by the container user (`$APP_UID`, usually 1654), for example `chown 1654 /path/to/data`.

Run another command by adding it at the end, for example `docker run --rm -v /path/to/data:/data --env-file /path/to/after-hours-decline.env after-hours-decline dry-run`.

### If it stops

Nothing breaks. Answers already sent stay, and invites that arrived meanwhile are handled the next time it runs.

A run answers nothing and logs why when:

- it can't read your working hours or your calendar, for example without a saved sign-in or after the sign-in expired,
- your Outlook working hours have no working days, or a time zone the service doesn't recognise,
- the computer clock is more than 5 minutes off (see [Clock check](#clock-check)),
- it would send more answers than `maxResponsesPerRun` (see [The response cap](#the-response-cap)),
- none of the calendar items could be read, or the calendar returned more than 50 pages of events. If a busy calendar reaches that limit, lower `horizonDays`.

`once` and `dry-run` then exit with code 1. `run` keeps running and tries again at the next poll. What the log holds is described in [Data and permissions](#data-and-permissions).

### Uninstall

1. Stop the service: end and delete the scheduled task, run `sudo systemctl disable --now after-hours-decline`, run `launchctl bootout gui/$(id -u)/local.after-hours-decline`, or remove the container with `docker rm -f after-hours-decline`.
2. Delete the data folder (`data` in the program's folder, the folder in `AHD_DATA_DIR`, or the folder you mounted at `/data`), then the program's folder. With Docker, also remove the image with `docker rmi after-hours-decline`.
3. Remove the service definition and the variables: `/etc/systemd/system/after-hours-decline.service` and `/etc/after-hours-decline.env`, `~/Library/LaunchAgents/local.after-hours-decline.plist`, or the Docker variables file. On Windows, remove each user variable with `[Environment]::SetEnvironmentVariable('AHD_ENCRYPTION_KEY', $null, 'User')`, using each variable's name. On macOS and Linux, remove the `export` lines from your shell profile.
4. Remove the app's access to your account:
   - Outlook.com account: [account.live.com/consent/Manage](https://account.live.com/consent/Manage)
   - Work or school account: an administrator removes the app's permissions in the Microsoft Entra admin center under Enterprise apps > the app > Permissions.

   If you registered the app yourself and nobody else uses it, you can also delete it under App registrations.

Answers already sent stay as they are.
