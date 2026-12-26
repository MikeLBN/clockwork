# Clockwork

[Website](https://mikelbn.github.io/clockwork/) | [Download](https://github.com/MikeLBN/clockwork/releases/latest/download/Clockwork.exe)

![Clockwork listing failed tasks, in dark mode](docs/clockwork.png)

The Task Scheduler window Microsoft should have made.

Clockwork is a nicer, modern interface for the Task Scheduler already in Windows. It is not a scheduler of its own: it shows and edits the same tasks, and Windows keeps and runs them. Close or delete Clockwork and they carry on.

One small `.exe`, built on WPF and the .NET Framework that already ship with Windows 10 and 11. Nothing to install.

- **Your tasks first.** Windows' own tasks sit in a separate view.
- **Any interval** from a minute to 31 days, exact to the second: 90 seconds, 1h 30m.
- **Type a schedule:** `every 90 seconds`, `weekdays at 8:30`, `first Monday at 9`, `every 15 minutes from 8:00 for 10 hours`, `when I unlock`.
- **See the next runs** while you edit.
- **After another task:** when it succeeds, fails or finishes. Plus lock and unlock, idle, waking from sleep, a network connecting, a crash, or any event by ID or query.
- **Nearly everything Windows can do,** including what its own window hides: priority, automatic maintenance, temporary tasks, runs without a console window.
- **Folders:** add one with + in the sidebar, or right-click a folder to add one inside it.
- **Other PCs** on your network.
- **Plain words** for schedules and results: "Weekdays at 08:00", "File not found".
- Run, stop, turn on or off, edit, duplicate, export, import, delete, for one task or many at once.
- History per task, with how long each run took.
- Follows Windows' light or dark mode and accent color.

Clockwork starts without administrator rights. When a change needs them, Windows asks once for that change. *Restart as admin* also shows the tasks Windows hides from standard users.

Anything the editor doesn't cover is kept as it is and can be changed with *Edit as XML*.

### Good to know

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

## Updates

Clockwork looks for a new release on GitHub when it starts and shows *Update to v…* in the sidebar. Nothing is installed until you click it. The download is checked against GitHub's SHA-256 before it replaces the old version. Click the version number to check by hand.

`Clockwork.exe --update` does it without a window, for example from a scheduled task. Exit code 0 means updated or already current.

## Languages

Clockwork is in English. It is ready for other languages, but they come from people who want them: see [TRANSLATING.md](TRANSLATING.md). It follows the language of Windows when there is a translation; the globe in the sidebar picks another one.

## Building

`build.bat` uses the C# compiler included with Windows. GitHub Actions builds, tests against the real Task Scheduler and publishes a release on every push to `main`.

## Disclaimer

**Made by Claude, Anthropic's AI model, directed by MikeLBN.** MikeLBN decided what it should do and steered the changes; Claude wrote the code.

It is provided "as is", without warranty of any kind, express or implied, including but not limited to the warranties of merchantability, fitness for a particular purpose and noninfringement. In no event shall MikeLBN, or anyone else involved in making it, be liable for any claim, damages, loss of data or other liability arising from the software or from using it. You use it at your own risk, so keep backups of anything that matters.

It is not an official product of Anthropic or of any company whose products it works with. Names and trademarks belong to their owners.

## Dependencies

- .NET Framework 4.8 (part of Windows), including WPF. No other libraries
- [Fluent UI System Icons](https://github.com/microsoft/fluentui-system-icons) by Microsoft, MIT ([license](licenses/fluent-ui-system-icons.txt)): only the icons it uses are included

## License

[MIT](LICENSE)
