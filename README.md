# TaskRoom Free

**Give each thing you do its own Windows desktop, and get to any of them with one hotkey.**

English · [简体中文](README.zh-CN.md)

![The TaskRoom switcher: a list of desktops with their names, numbers and notes, and a box to type in](docs/images/switcher.png)

### [Download for Windows 11](https://github.com/taskroom-app/taskroom/releases/latest)

Free and open source. For Windows 11 24H2 or later on a 64-bit Intel or AMD computer. No account, no ads, no internet connection.

## What it fixes

Windows 11 has virtual desktops, but everyday things take too many steps:

| You want to | Windows alone | With TaskRoom Free |
|---|---|---|
| Go from desktop 1 to desktop 4 | `Win+Ctrl+→` three times, or Task View | `Ctrl+Alt+4` |
| Go back to where you just were | Remember which way it was | `Ctrl+Alt+\`, and the same key to return |
| Move a window to another desktop | Open Task View and drag it | `Ctrl+Alt+Shift+\` |
| Undo that move | Find the window and drag it back | `Ctrl+Alt+Shift+Z` |
| See which desktop you are on | Open Task View | A small label in the corner of the screen |
| Remember what you were doing there | | A note that appears when you come back |

TaskRoom works with the desktops that Windows already has. `Win+Tab` and `Win+Ctrl+←/→` keep working, and if you stop using TaskRoom, your desktops and windows stay as they are.

## What it does

**Switch.** Go to the last desktop, to a number, or to the previous or next one. Or open the list, type a few letters and press Enter. A name that does not exist yet becomes a new desktop.

**Move windows.** Send the current window away and stay where you are, take it along, or pick several open windows and move them together. Show a program on all desktops, for example your music player.

**Know where you are.** The label shows the number and name of the desktop. Leave a note on a desktop, such as "waiting for Anna's numbers", and it appears when you come back.

**Keep private things private.** Choose programs, such as a messenger. One hotkey puts away all their windows and mutes them, and the same hotkey brings everything back. Before you share your screen, another hotkey leaves only the current window.

**Small helpers.** Stick a note on a program, and it shows up whenever you use that program. Unplug a display and plug it in again, and your windows go back to their places. If a window suddenly jumps in front of you, a list shows which program it was.

![A sticky note on a program window, and the card that lists the most important hotkeys](docs/images/notes.png)

### Hotkeys

| Hotkey | What it does |
|---|---|
| `Ctrl+Alt+Enter` | List all desktops, find one or create one |
| `Ctrl+Alt+\` | Go to the desktop you used last, and back |
| `Ctrl+Alt+1` … `9` | Go to a desktop by number |
| `Ctrl+Alt+[` and `]` | Previous and next desktop |
| `Ctrl+Alt+Shift+\` | Send the current window to the desktop you used last, and stay here |
| `Ctrl+Alt+Shift+[` and `]` | Take the current window to the previous or next desktop |
| `Ctrl+Alt+Shift+Z` | Undo the last window move |
| `Ctrl+Alt+X` | Put away and mute your private programs, and bring them back |
| `Ctrl+Alt+Shift+X` | Leave only the current window for screen sharing, and bring the rest back |
| `Ctrl+Alt+Shift+M` | Stick a note on the current program |

You need two of them to start: `Ctrl+Alt+Enter` and `Ctrl+Alt+\`. In the list, `F1` shows the keys for everything else: rename, delete, write a note, move windows. All hotkeys in the table can be changed in the settings.

**If your keyboard has an AltGr key.** On many European keyboards, `AltGr` counts as `Ctrl+Alt` and types characters such as `@` or `€`. TaskRoom checks your keyboard layouts and leaves those combinations alone. The number keys then move together to `Ctrl+Alt+Shift+1` … `9`, or to `Ctrl+Alt+Win+1` … `9`. If another program already uses a hotkey, TaskRoom takes a second choice. The tray menu and the settings always show the keys that really work, with the names printed on your keyboard.

In Word and WPS, `Ctrl+Alt+1` to `3` set headings, so TaskRoom releases the number keys while one of them is in front.

## Free and full version

The free edition is complete for working with desktops. It has no time limit, no locked buttons and no pop-ups; a link to the full version is in the tray menu and at the end of the settings. The full version in the Microsoft Store adds two things for people who work on several projects or bill by the hour.

| | TaskRoom Free | [TaskRoom, full version](https://apps.microsoft.com/detail/9PJR2GKVZ3GF?cid=github) |
|---|:---:|:---:|
| Switch, create, rename and delete desktops | ✓ | ✓ |
| Send windows, take them along, undo | ✓ | ✓ |
| Desktop label, notes, sticky notes | ✓ | ✓ |
| Put away private programs, clear for screen sharing | ✓ | ✓ |
| Windows return to their places after a display reconnects | ✓ | ✓ |
| Change every hotkey, command line | ✓ | ✓ |
| **One-click start:** open all programs, folders and web pages of a desktop at once, and let a program always open on a certain desktop | | ✓ |
| **Hours:** time per desktop by day and month, add meetings, set an hourly rate, export to Excel | | ✓ |
| Installation | Download here, not code-signed | Microsoft Store, signed |
| Updates | You download new versions yourself | Automatic |
| Source code | Open, GPL-3.0 | Not published |
| Price | Free | £5.99 once, after a free 30-day trial |

The price in other countries is shown in the Store.

![Full version only: a month of hours and amounts per desktop, an hourly rate, and the button to export to Excel](docs/images/hours.png)

*Hours, with example data. This window is in the full version only, not in TaskRoom Free.*

**[Try the full version free for 30 days in the Microsoft Store](https://apps.microsoft.com/detail/9PJR2GKVZ3GF?cid=github)**

*December 2026: Microsoft is still reviewing the public release of the full version. If the Store page does not open yet, please try again in a few days.*

Both versions use the same Windows desktops, so your desktops and their names are there in either one. Notes and settings are kept separately and do not move over. Run only one of them at a time, because they use the same hotkeys: exit TaskRoom Free before you start the full version. If you forget, TaskRoom Free exits by itself after a few seconds; restart the full version once so that it gets all its hotkeys.

## Install

1. Get the installer (`TaskRoom-Free-Setup-…-x64.exe`) from the [latest release](https://github.com/taskroom-app/taskroom/releases/latest). It installs for your account only and does not need administrator rights. If you would rather not install anything, take the zip, unpack it and start `TaskRoomFree.exe`.
2. Check the file. In PowerShell, in your download folder:

   ```powershell
   Get-FileHash .\TaskRoom-Free-*-x64.*
   ```

   The result must match the line for the same file in `SHA256SUMS.txt` on the release page (capital or small letters make no difference). If it does not match, delete the file and download it again.
3. Run it. The first time, a one-minute tour lets you try the most important keys on your own windows.

   <img src="docs/images/tour.png" width="560" alt="The first page of the tour, with the buttons Try it in 1 minute and Skip and start">

**Windows will probably warn you.** The files here are not code-signed, so Windows does not know who made them, and SmartScreen may show "Windows protected your PC". That warning is correct: check the SHA-256 first, then decide. If you want to continue, choose **More info**, then **Run anyway**. If Smart App Control is on, Windows may block the file with no way to continue. Leave Smart App Control on. The [full version](https://apps.microsoft.com/detail/9PJR2GKVZ3GF?cid=github) from the Microsoft Store is signed.

**Updates.** TaskRoom Free never goes online, so it cannot tell you about new versions. On GitHub you can choose **Watch**, **Custom**, **Releases** to get a message. Run the new installer over the old version, and your settings and notes stay.

**Uninstall.** In Windows Settings under Apps. The app first puts back all windows it has put away. You are asked whether to delete your settings too. If you used the zip, switch off **Start with Windows** in the tray menu, choose **Exit** and delete the folder.

## Requirements

- Windows 11 version 24H2 or later (build 26100). To see yours, press `Win+R` and enter `winver`.
- A 64-bit Intel or AMD processor. Windows on Arm is not supported.
- .NET is included.
- The app speaks English, Chinese, Japanese, Korean and Thai.

## Privacy

TaskRoom Free makes no internet connection. It has no account, no ads and no analytics. Links to the full version open the Store or your browser, and only when you click them.

It saves these things on your computer, in `%LOCALAPPDATA%\TaskRoom Free`:

- your settings, desktop names, notes, and the programs you chose to keep private or to show on all desktops
- which open window belongs to which desktop, by a number that Windows gives it
- while private programs are put away: which windows they are, where they came from, and what was muted
- a log for finding problems: times, errors, desktop switches, which TaskRoom hotkeys were pressed, and names of programs whose windows were moved or came to the front. The last part can be switched off.

Window titles are shown in lists but never saved. The log does not contain what you type. To delete everything, exit the app and delete that folder.

The [privacy policy of the full version](https://taskroom-app.github.io/privacy/) says the same about the parts both have in common.

## How it works, and its limits

Windows has no official way for a program to create desktops or to move other programs' windows between them. TaskRoom uses interfaces inside Windows that Microsoft does not document, like other tools of this kind. That has consequences:

- **A big Windows update can break it.** At every start, TaskRoom checks that the interfaces look as expected and compares what they say with what Windows has recorded. If something does not match, it tells you, changes nothing and does not start. You then need a new version of TaskRoom.
- It is developed and tested on version 26H2 (build 26300). 24H2 and 25H2 use the same interfaces but were not tested one by one, so [reports](https://github.com/taskroom-app/taskroom/issues) are welcome.
- Windows of programs that run as administrator cannot be moved.
- Programs you put away can still show Windows notifications. Switch on Do Not Disturb if that matters. Their windows wait on a temporary desktop, which you can see with `Win+Tab`.
- Store apps such as Calculator share one host program, so they cannot be put away one by one.
- A browser counts as one program. You cannot put away a single tab.

TaskRoom never closes your programs. When you exit it, everything that was put away comes back first.

## Command line

`taskroomctl.exe` is in the same folder as the app and controls it from scripts, for example from AutoHotkey:

```powershell
taskroomctl switch Report        # go to this desktop, or create it
taskroomctl goto 2               # by number
taskroomctl back
taskroomctl note . "ask about the invoice"    # note on the current desktop
taskroomctl private on
taskroomctl help                 # all commands
```

It works only for your own Windows account, on this computer. Its messages are in Chinese for now.

## Build from source

You need Windows 11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
git clone https://github.com/taskroom-app/taskroom.git
cd taskroom
dotnet build TaskRoom.slnx -c Release
dotnet run --project tests/TaskRoom.Tests
.\src\TaskRoom.App\bin\Release\net10.0-windows\TaskRoomFree.exe
```

`installer\build.ps1` makes the zip and the installer.

## Contributing

Bug reports, translations and code are welcome. Please read [CONTRIBUTING.md](CONTRIBUTING.md) first: contributions may also be used in the paid full version, and the pull request asks you to agree to that. Security problems go to [the address in SECURITY.md](SECURITY.md), not into an issue. What changed in each version is in the [changelog](CHANGELOG.md).

Questions: [open an issue](https://github.com/taskroom-app/taskroom/issues) or write to taskroomapp@outlook.com.

## License

Copyright © 2026 Henri Wang. TaskRoom Free is licensed under the [GNU General Public License, version 3 only](LICENSE) (GPL-3.0-only). The name TaskRoom and the logo are not covered by it: if you publish your own version, give it another name and icon.

The definitions of the desktop interfaces come from [MScholtes/VirtualDesktop](https://github.com/MScholtes/VirtualDesktop) (MIT). See [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
