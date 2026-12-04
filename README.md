# Sticky Reminder

Sticky notes with reminders that stay on your Windows desktop.

## Install

Download `StickyReminderSetup.exe` from [Releases](https://github.com/qkrs/sticky-reminder/releases/latest) and run it (building locally puts it in `dist\`). It installs for your account only (no administrator rights), adds Start menu and desktop shortcuts and can start the app with Windows.

Uninstall from **Settings > Apps > Installed apps**. Your notes are kept unless you choose to delete them.

The installer is not code-signed, so Windows SmartScreen may warn about it on other PCs: choose **More info > Run anyway**.

To run without installing, double-click `StickyReminder.exe`.

## Features

- Create, recolor, move, resize and delete notes
- Pin each note **always on top** or **desktop only** (behind your apps)
- Reminders: quick presets or a custom date and time, once, daily or weekly
- Due notes come to the front, flash, chime and show a notification, with Done and Snooze buttons
- Tray icon: new note, show all, start with Windows, mute, exit
- Notes save automatically to `%APPDATA%\StickyReminder`

Reminders can't ring while the app is closed or the PC is off or asleep. Overdue ones ring once it's running again.

## Build

Uses the C# compiler that ships with Windows, so there is nothing to install. Exit the app first, then:

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

## Test

```powershell
powershell -ExecutionPolicy Bypass -File test\smoke.ps1
powershell -ExecutionPolicy Bypass -File test\installer.ps1
```

The installer test works in a sandbox and does not install the app.

The test opens note windows briefly and uses a temporary data folder. It writes `test\screenshot.png`, which captures the screen area around the notes.
