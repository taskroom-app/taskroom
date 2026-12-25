# Contributing

Bug reports, translations and code are welcome. For anything larger than a small fix, please open an issue first, so we can agree on it before you spend time.

## Before you send code: how your contribution is licensed

TaskRoom has two editions made by the same person. TaskRoom Free, in this repository, is licensed under **GPL-3.0-only**. The full version in the Microsoft Store is a paid program whose source is not published.

**Your contribution may also be used in the paid full version.** By opening a pull request you agree that:

1. You wrote the contribution yourself, or you have the right to submit it under these terms.
2. Everyone gets it under GPL-3.0-only, like the rest of this repository.
3. In addition, you give the maintainer, Henri Wang, a permanent, worldwide, non-exclusive, free-of-charge and irrevocable license to use, change, distribute and sublicense it under other terms, including in the paid full version.

You keep the copyright in what you wrote. The pull request template has a checkbox for this, and only pull requests with the box checked can be merged. If you would rather not agree, an issue that describes the problem or the idea helps just as much.

## Build and test

You need Windows 11 24H2 or later and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). There are no other dependencies.

```powershell
dotnet build TaskRoom.slnx
dotnet run --project tests/TaskRoom.Tests
```

The tests do not touch your real windows or desktops. The program is then at `src\TaskRoom.App\bin\Debug\net10.0-windows\TaskRoomFree.exe`. Before you start it, exit an installed TaskRoom from its tray icon: two copies would compete for the same hotkeys.

To try your own build without touching your settings, give it another data folder:

```powershell
$env:TASKROOM_DATA_DIR = "$PWD\.data"
.\src\TaskRoom.App\bin\Debug\net10.0-windows\TaskRoomFree.exe
```

It still works on your real Windows desktops.

`installer\build.ps1` makes the files of a release in `dist\`: the zip, and the installer if [Inno Setup](https://jrsoftware.org/isinfo.php) 6.3 or later is installed.

## Where things are

| Folder | What is in it |
|---|---|
| `src/TaskRoom.Core` | Desktops, windows, notes and moves, without any Windows calls. Most tests are about this. |
| `src/TaskRoom.Win32` | Everything that talks to Windows, including the virtual desktop interfaces in `VirtualDesktopApi.cs` |
| `src/TaskRoom.App` | Tray icon, switcher, settings, tour, hotkeys (WPF) |
| `src/TaskRoom.Localization` | All text in the user interface, in `strings.txt` |
| `src/TaskRoom.Watchdog` | A small helper that cleans up if the app ends unexpectedly |
| `tools/TaskRoom.Ctl` | The `taskroomctl` command line |
| `tests/TaskRoom.Tests` | Tests, with a small runner of their own |
| `installer` | Release script and installer |

## Text in the user interface

Every text needs all five languages: English, Chinese, Japanese, Korean and Thai. The code contains the Chinese sentence, as `T("…")` or, with values in it, `F($"…")`. That sentence is also the key in `src/TaskRoom.Localization/strings.txt`, where the other languages follow. The tests list everything that is missing.

If you do not speak all five, write the ones you know, use a translation tool for the others, and say so in the pull request. They are checked before a release.

## Comments and language

Most code comments are in Chinese. Comments in English are just as welcome, and so are issues and pull requests in either language. Please keep existing comments unless your change makes them wrong.

## Things that must stay true

- The app never closes someone's programs, and never leaves a window where its owner cannot find it.
- If the Windows desktop interfaces do not look as expected at start, the app does not call them.
- No internet connection, no analytics, no administrator rights.
- No window titles in the log.

## Name and logo

The name TaskRoom and the logo are not covered by the GPL. If you publish your own version, please give it another name and icon.
