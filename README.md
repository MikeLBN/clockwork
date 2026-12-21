# Clockwork

A light, modern manager for Windows Task Scheduler. One small `.exe`, built on WPF and the .NET Framework that already ship with Windows 10 and 11. Nothing to install.

- **Your tasks first.** Windows' own tasks sit in a separate view.
- **Plain words** for schedules and results: "Weekdays at 08:00", "File not found".
- Run, stop, turn on or off, edit, duplicate, export, import, delete, for one task or many at once.
- History per task, with how long each run took.
- Follows Windows' light or dark mode and accent color.

Clockwork starts without administrator rights. When a change needs them, Windows asks once for that change. *Restart as admin* also shows the tasks Windows hides from standard users.

Anything the editor doesn't cover (event triggers, several actions) is kept as it is and can be changed with *Edit as XML*.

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
