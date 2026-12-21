# Clockwork

A light, modern manager for Windows Task Scheduler. One small `.exe`, built on WPF and the .NET Framework that already ship with Windows 10 and 11. Nothing to install.

- **Your tasks first.** Windows' own tasks sit in a separate view.
- **Any interval, down to 2 seconds.** Task Scheduler stops at one minute; Clockwork gets below it with native triggers that take turns, so Windows runs them on its own.
- **Type a schedule:** `every 90 seconds`, `weekdays at 8:30`, `first Monday at 9`, `every 15 minutes from 8:00 for 10 hours`, `when I unlock`.
- **See the next runs** while you edit.
- **After another task:** when it succeeds, fails or finishes. Plus lock and unlock, idle, waking from sleep, a network connecting, a crash, or any event by ID or query.
- **Everything Windows can do,** including what its own window hides: priority, automatic maintenance, temporary tasks, runs without a console window.
- **Other PCs** on your network.
- **Plain words** for schedules and results: "Weekdays at 08:00", "File not found".
- Run, stop, turn on or off, edit, duplicate, export, import, delete, for one task or many at once.
- History per task, with how long each run took.
- Follows Windows' light or dark mode and accent color.

Clockwork starts without administrator rights. When a change needs them, Windows asks once for that change. *Restart as admin* also shows the tasks Windows hides from standard users.

Anything the editor doesn't cover is kept as it is and can be changed with *Edit as XML*.

### Good to know

- Windows allows 48 triggers per task. Repeating every N seconds uses 60 / N of them, so every 2 seconds takes 30. In Windows' own Task Scheduler you will see them one by one.
- *No console window* starts the program through `conhost.exe --headless`, which Microsoft doesn't document. Windows then records every run as succeeded.

| Key | |
|---|---|
| Ctrl+F | Search |
| Ctrl+N | New task |
| Ctrl+R | Run or stop |
| Enter | Edit |
| Space | Turn on or off |
| Del | Delete |
| F5 | Refresh |

## Building

`build.bat` uses the C# compiler included with Windows. GitHub Actions builds, tests against the real Task Scheduler and publishes a release on every push to `main`.
