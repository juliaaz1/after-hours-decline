# Privacy

After-hours decline is a background service that runs on your computer. This page says what it reads, what it sends and what it keeps.

## What it does with your data

- It acts on behalf of the person who signed in and asks only for two Microsoft Graph permissions: `Calendars.ReadWrite`, to read your invites and send the answers, and `MailboxSettings.Read`, to read your Outlook working hours. The setup guide lists them.
- It reads your meeting invites from your calendar, and your working hours, days and mailbox time zone from your Outlook settings. The title of an invite is used only to match the words on your never-answer list, and the organizer's address only to match the addresses and domains on it.
- It sends one answer for each invite it declines or marks tentative, with the message from your settings, if you set one. The organizer gets that answer. For a recurring series that is outside your hours, the answer goes to the whole series. It sends nothing else and changes nothing else in your mailbox.
- It stores your saved sign-in. Windows data protection, the macOS Keychain or the Linux system keyring protects it for your user. Where the system keyring can't be reached, such as a Linux server without a desktop session, a system-wide systemd service or Docker, and on any system with `AHD_TOKEN_PROTECTION=key`, it is a file in its data folder encrypted with your `AHD_ENCRYPTION_KEY`. Each data folder has its own saved sign-in.
- It keeps `first-run.txt` in its data folder. The file holds the time of the first real run and the ID of the signed-in account.
- It keeps `settings.yaml`, your settings: how to answer, the message to organizers, the never-answer lists, the check settings and, if you enter them, the app ID and tenant. The settings window edits the file. The first time it saves over the file, it keeps a copy of the old file next to it with `.bak` added to its name (`settings.yaml.bak`).
- On macOS and Linux, Run in the background writes the variables the service needs, which can include `AHD_ENCRYPTION_KEY`, into its LaunchAgent or into `~/.config/systemd/user/after-hours-decline.env`. Only your user can read them. On Windows it adds one value to your user's Run list in the registry.
- It keeps no invite titles, organizer addresses or attendees on disk, and no cache of your calendar. The Preview page in the settings window shows invite titles and organizer addresses on screen while you look at it. It doesn't save them.
- After each `run` or `once` check, it writes `status.json` in its data folder. The file holds the time of the check, whether it worked, how many invites were declined, answered tentative, left alone and failed, the poll interval, the process ID, a short error message when a check failed, whether the saved sign-in was missing, expired or made for a different app or tenant, the settings problem with the time of the last try when the service can't use the saved settings, and the working hours it read from Outlook. It never holds tokens, message text, invite titles or organizer addresses.
- `run` and `once` also write a log file, `after-hours-decline.log`, in the data folder. At 1 MB it is renamed to `after-hours-decline.log.1`, and a new file starts. The log holds counts, times, the working hours line, the paths of its own files, and error types or codes. It never includes invite titles, organizer names or addresses, message text or tokens. On macOS and Linux only your user can read it.

The log and `status.json` hold no invite content.

The full list of permissions, hosts and stored files is in [Data and permissions](SETUP.md#data-and-permissions).
