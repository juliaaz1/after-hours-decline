# Setup

## What it does

after-hours-decline is a background service. Every few minutes it reads your Outlook working hours and your unanswered meeting invites. It declines (or marks tentative) the ones that fall outside your working hours, with an optional note to the organizer.

Example: your working hours are Monday to Friday, 9:00 to 17:00. Someone invites you to a meeting on Saturday at 10:00. The service declines it and sends your note.

Example: your hours end at 17:00 and an invite runs from 16:30 to 17:30. By default the service leaves it alone. Set `partlyOutside` to `tentative` or `decline` to answer it.

## Setup

1. Get the program. Download the file for your system from the [Releases page](https://github.com/juliaaz1/after-hours-decline/releases) and unpack it: `win-x64` for Windows, `osx-arm64` for a Mac with Apple silicon, `linux-x64` for Linux. You get a folder with one program, `after-hours-decline` (`after-hours-decline.exe` on Windows), `settings.example.yaml` and the licence. Nothing else needs to be installed.

   - Windows: before you unzip it, right-click the zip, choose Properties and tick Unblock.
   - macOS: if macOS says it can't verify the developer, run `xattr -d com.apple.quarantine after-hours-decline` in that folder. The program isn't signed by Apple.

   To build it from source instead, use the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0):

   ```
   dotnet publish src/AfterHoursDecline -c Release -r win-x64 --self-contained -p:PublishSingleFile=true
   ```

   Use `-r linux-x64` for Linux or `-r osx-arm64` for a Mac. The result is one executable named `after-hours-decline` in `src/AfterHoursDecline/bin/Release/net10.0/<rid>/publish/`.

2. Set environment variables.

   | Name | Meaning |
   |---|---|
   | `AHD_ENCRYPTION_KEY` | Required. Base64 text for 32 bytes. Encrypts the saved sign-in. |
   | `AHD_MS_CLIENT_ID` | Required. The application (client) ID of your Entra app. |
   | `AHD_MS_TENANT` | Optional. Your work tenant ID or domain. Default `organizations` (any work or school account). Use `consumers` for an Outlook.com account. A blank value counts as unset. |
   | `AHD_SETTINGS` | Optional. Path to the settings file. Default `./settings.yaml`. |
   | `AHD_DATA_DIR` | Optional. Folder for the encrypted sign-in file, the first-run date and the lock file. Default `./data`. |

   Create the encryption key once and keep it. In PowerShell:

   ```
   [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
   ```

   With openssl:

   ```
   openssl rand -base64 32
   ```

   If you change the key, the saved sign-in can't be read and you have to sign in again.

3. Register your own app in Microsoft Entra. See [Connecting Outlook](#connecting-outlook-and-microsoft-365).

4. Set your working hours in classic Outlook for Windows (File > Options > Calendar > Work time): the days, the start and end times and the time zone. The service reads them from there.

   Microsoft's Graph documentation notes that working hours set in new Outlook or Outlook on the web aren't currently supported. Graph also gives one start time and one end time for all your working days, so different hours on different days aren't supported.

   Before you use `run`, check what the service reads. The first line `dry-run` prints shows it, for example `Working hours: Mon, Tue, Wed, Thu, Fri 09:00-17:00 Europe/London`. Compare the days, times and time zone with what you expect. Every run also logs that line.

   If Outlook has a custom time zone for your working hours, the service logs a message that the zone isn't recognised and answers nothing. Pick a standard time zone in your Outlook working hours. The same happens if no working days are set: the message asks you to set your working hours in Outlook. With `run`, the service keeps running, logs the message and tries again at each poll. With `once` or `dry-run`, it exits with code 1.

5. Copy `settings.example.yaml` to `settings.yaml` and edit it.

   | Setting | Meaning |
   |---|---|
   | `horizonDays` | How many days ahead to look. 1 to 365, default 60. |
   | `pollMinutes` | Minutes between checks in `run`. 1 to 60, default 5. |
   | `action` | `decline` (default) or `tentative`. Used for an invite entirely outside your hours. |
   | `partlyOutside` | `ignore` (default), `tentative` or `decline`. Used for an invite only partly outside your hours. |
   | `message` | Sent to the organizer with the answer. Up to 1000 characters. Leave it out to send no message. |
   | `handleExistingInvites` | `false` (default) or `true`. See [First run](#first-run). |
   | `maxResponsesPerRun` | 1 to 500, default 20. See [The response cap](#the-response-cap). |
   | `allow` | Invites from these `organizers` (email addresses), from these `domains` (for example `example.com`) or with a subject that contains one of the `titleContains` words are never answered. Matching ignores case. |

   The settings are read when the program starts. After you change `settings.yaml`, restart `run`.

6. Sign in:

   ```
   after-hours-decline sign-in
   ```

   Run it in a normal terminal window so the browser can open. The sign-in is saved, encrypted, in the data folder.

7. Preview what it would answer. Nothing is sent:

   ```
   after-hours-decline dry-run
   ```

   The first line shows the working hours the service read (see step 4). Each line after it shows the action and the start time in your Outlook working-hours time zone, such as `decline 2026-03-14 10:00`. An all-day invite shows its first day, such as `decline 2026-03-14 all day`. It never prints the title of a meeting.

   Before the first real run, the invites you already have are held back by the first run (see [First run](#first-run)). `dry-run` still lists the ones it would answer, as `held` lines such as `held decline 2026-03-14 10:00`, so you can check them against your working hours. A real run leaves them alone.

8. Answer once, or keep running:

   ```
   after-hours-decline once
   after-hours-decline run
   ```

Commands:

| Command | What it does |
|---|---|
| `run` | Checks every poll interval until stopped. |
| `once` | Checks one time and answers. |
| `dry-run` | Prints the answers a run would send and sends nothing. |
| `sign-in [--device-code]` | Signs in and saves the token. |

Ctrl+C and SIGTERM stop the program. If that happens while it is answering, it logs how many invites it answered before it stopped. A stopped `once` or `dry-run` exits with code 1.

Each command takes no other arguments. The only exception is `--device-code` after `sign-in`. Anything else prints the usage and exits with code 1.

## Connecting Outlook and Microsoft 365

Each person registers their own app. There is no shared app and no client secret.

1. In the Microsoft Entra admin center, go to App registrations and create a new registration. Under supported account types, choose "Any Entra ID Tenant + Personal Microsoft accounts" (older screens say "Accounts in any organizational directory and personal Microsoft accounts"). Then the same app works for a work account and for an Outlook.com account.
2. Under Authentication, add a platform "Mobile and desktop applications" with the redirect URI `http://localhost`.
3. On the same page, turn on "Allow public client flows". This is needed for device code sign-in.
4. Under API permissions, add the delegated Microsoft Graph permissions `Calendars.ReadWrite` and `MailboxSettings.Read`.
5. Copy the application (client) ID into `AHD_MS_CLIENT_ID`.

If you change the account type after registering and Entra says "requestedAccessTokenVersion is invalid", open the app's Manifest, set `requestedAccessTokenVersion` (under `api`) to `2`, save, then change the account type.

Leave `AHD_MS_TENANT` unset to use the default `organizations`, which accepts any work or school account, or set it to your tenant ID.

For an Outlook.com account, set `AHD_MS_TENANT=consumers` before you run `after-hours-decline sign-in`.

A work or school account may need admin approval, depending on whether your tenant lets users approve apps themselves. If sign-in says "Need admin approval", someone with the Global Administrator, Application Administrator or Cloud Application Administrator role approves the app once. In the Entra admin center they go to App registrations > All applications > your app > API permissions and choose `Grant admin consent for <your organization>`. Being an administrator of your own computer is not enough.

### Where to sign in

Run `sign-in` in a normal terminal window so the browser can open. You can sign in on any machine with a browser, then copy the encrypted token file `tokens-owner.bin` from its data folder to the data folder where the service runs, for example the Docker `/data` volume. Use the same `AHD_ENCRYPTION_KEY` on both.

For a machine without a browser, run `after-hours-decline sign-in --device-code` and follow the printed message. Some tenants block device code sign-in. If yours does, sign in on another machine and copy the file.

If the sign-in expires, the service logs a message to run `sign-in` again.

## How it behaves

### First run

By default only invites created after the first real run are handled. The first `once` or `run` saves the time in `first-run.txt` in the data folder, and older invites are left alone.

`dry-run` doesn't start that clock. Before the first real run, it lists the invites you already have that would be answered if they were handled, marked `held`, such as `held decline 2026-03-14 10:00` or `held decline 2026-03-14 all day`. Times are in your Outlook working-hours time zone. Check them against your working hours. A real run never answers held invites, and they don't count toward the response cap. After the first real run, `held` lines show invites created before it.

Set `handleExistingInvites: true` to handle older invites too. In that mode the service doesn't write the marker.

If `first-run.txt` can't be read, delete it. The next real run records a new time.

### The response cap

`maxResponsesPerRun` (default 20) limits how many invites a single run can answer, so one run can't send a large burst of answers. It doesn't check that your working hours are right. The `dry-run` check in [Setup](#setup) step 4 does that. If one run would answer more invites than the cap, it answers none, logs how many it would have answered and exits with code 1 for `once` and `dry-run`. `dry-run` still prints the list. In `run` it tries again on the next poll.

When this happens:

1. Run `after-hours-decline dry-run` and look at the `Working hours:` line and the list.
2. If the hours or times are wrong, fix your working hours in Outlook.
3. If the list is what you expect, raise `maxResponsesPerRun` in `settings.yaml` (up to 500), or let it answer in smaller batches by lowering `horizonDays`.

### What it never answers

- Meetings you organized.
- Invites you already answered.
- Invites that don't ask for a response.
- Invites with no organizer address.
- Cancelled invites.
- Meetings that have already started.
- Anything on your `allow` list.

If the organizer moves a meeting you had accepted, Outlook marks it unanswered again, so the service checks the new time like a new invite. The meeting keeps its original creation time, so one created before the first run stays skipped unless `handleExistingInvites` is `true`.

A recurring series is answered one occurrence at a time. Occurrences inside your working hours are left for you.

If an answer fails, the service logs a warning and tries that invite again on the next poll.

## Running it

It needs any always-on machine: a home server, a small cloud container or your own PC.

Only one copy runs at a time for each data folder. While `run`, `once` or `dry-run` is running, it holds the lock file `run.lock` in the data folder. A second copy with the same data folder logs that another copy is already running and exits with code 1. To use `dry-run` or `once` while the service is running, stop the service first.

### Single executable

Run `after-hours-decline run` with the environment variables set. To start it at boot, use your system's service tool (Task Scheduler, systemd or similar). There, set `AHD_SETTINGS` and `AHD_DATA_DIR` to absolute paths. The defaults start with `./`, which means the working directory, and under Task Scheduler that is usually `C:\Windows\System32`.

On Windows with Task Scheduler:

1. Create a task with the trigger "At log on" (or "At startup").
2. Add an action that starts `after-hours-decline.exe` with the argument `run`, and set "Start in" to the program's folder.
3. Set four environment variables for the account the task runs as, for example with `setx`: the two required ones, `AHD_ENCRYPTION_KEY` and `AHD_MS_CLIENT_ID`, plus `AHD_SETTINGS` and `AHD_DATA_DIR` set to full paths. Add `AHD_MS_TENANT` if you need it.
4. In the task's Settings tab, turn on "If the task fails, restart every" and leave "Stop the task if it runs longer than" off.

### Docker

```
docker build -t after-hours-decline .
docker run -d --name after-hours-decline --restart unless-stopped \
  -v /path/to/data:/data \
  -e AHD_ENCRYPTION_KEY=... \
  -e AHD_MS_CLIENT_ID=... \
  after-hours-decline
```

The `/data` volume holds `settings.yaml` and the encrypted sign-in file. Sign in on a machine with a browser, then copy `tokens-owner.bin` into that folder. Pass `AHD_MS_TENANT` with `-e` if you need it.

On Linux, the data folder you mount must be writable by the container user (`$APP_UID`, usually 1654), for example `chown 1654 /path/to/data`.

Run another command by adding it at the end, for example `docker run --rm -v /path/to/data:/data -e ... after-hours-decline dry-run`. Stop the service container first (`docker stop after-hours-decline`), because only one copy can use the data folder at a time.

### If it stops

Nothing breaks. Answers already sent stay, and invites that arrived meanwhile are handled the next time it runs.

If it can't read your working hours or your calendar, it answers nothing for that run and logs why. Logs go to stderr and hold counts, dates and your working hours only, never meeting titles, names or addresses.

Exit codes:

| Code | Meaning |
|---|---|
| 0 | Success. |
| 1 | A failure. The run was skipped (a read failed or the response cap was hit), an answer failed, sign-in failed, another copy is already running with the same data folder, a `once` or `dry-run` was stopped, or you typed an unknown command or an extra argument. |
| 2 | A settings problem: a missing or invalid environment variable or an invalid `settings.yaml`. The message says which. |

In `run` mode a failed poll doesn't stop the service. It logs the problem and tries again at the next poll.
