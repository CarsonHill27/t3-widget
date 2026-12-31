# Working on T3 Widget

Instructions for coding agents. People are welcome to read it too, but [CONTRIBUTING.md](CONTRIBUTING.md) is the shorter start.

T3 Widget is a Windows desktop widget (C#, WPF, .NET 10) that shows T3 Code's usage limits and thread status. It reads T3 Code's local files. [docs/how-it-works.md](docs/how-it-works.md) explains those files, the status rules, the updater and how the window behaves. Read it before changing `T3Data.cs`, `TokenData.cs`, `Updater.cs`, or the menu and desktop code in `WidgetWindow.cs`.

## Coding agent

Local Qwen (`Qwen Code`, registered as `acpRegistry_qwen_code`, running locally via Strata) is the coding agent for this project. The orchestrator delegates coding tasks to Qwen agents, then reviews and verifies their changes — building, running and testing by hand — before pushing.

## Rules that matter most

1. **Raising `<Version>` ships to everyone.** When a push to `main` contains a version that hasn't been released, GitHub Actions publishes it and every installed widget installs it within hours. Only raise it when the user asked for a release and the build has been run and looked at. Leave it alone for docs and unfinished work.
2. **Never write to T3 Code's files.** Open the database read-only, with pooling off, and close it after each read. Share files with `FileShare.ReadWrite | FileShare.Delete`.
3. **No network use apart from the updater.** No telemetry, and never read T3 Code's logins, tokens or `secrets` folder.
4. **Don't loosen the updater's checks.** It must refuse a download without a SHA-256 checksum, one that doesn't match, or one from any address other than this repo's releases. It must put the old exe back if the new one doesn't report that it started.
5. **Keep personal data out of the repo.** Thread and project names are private. Screenshots and examples use made-up ones.

## Build and run

```powershell
dotnet build -c Release
dotnet test tests/T3Widget.Tests
dotnet publish -c Release -o "$env:TEMP\t3widget-test"
& "$env:TEMP\t3widget-test\T3Widget.exe"
```

- Only one widget runs at a time. A second one exits silently, so quit the running one first.
- `app\` is ignored by Git, and `app\T3Widget.exe` may be the copy someone uses every day. Publish test builds somewhere else.
- Build scratch goes to `%LOCALAPPDATA%\T3Widget\build` (see `Directory.Build.props`), because this folder may be synced by OneDrive.
- Set `T3CODE_HOME` to point the widget at a folder of made-up data. It needs `caches\*.json`, `userdata\statev2.sqlite` and `userdata\server-runtime.json`. When `T3CODE_HOME` is set without `QWEN_HOME`, Qwen token logs are read from `<T3CODE_HOME>\.qwen\usage` instead of `%USERPROFILE%\.qwen\usage`.
- `T3CODE_HOME` doesn't move the widget's own settings. Those are always in `%LOCALAPPDATA%\T3Widget\settings.json`, so back that file up before testing anything that changes them.
- Launching with `Start-Process` from a non-interactive or agent shell can exit the widget when the shell closes. Launch through Explorer instead to keep it running on the desktop: `Start-Process explorer.exe -ArgumentList '"<path-to-T3Widget.exe>"'`.

## Where things are

| File | What it does |
| --- | --- |
| `App.cs` | Start-up, the refresh loop and the update flow |
| `T3Data.cs` | Reads T3 Code's files, works out thread status, pace and local Qwen's state, and formats times |
| `TokenData.cs` | Totals tokens per thread, provider and day, from T3 Code's database and the Qwen logs |
| `QwenLogs.cs` | Reads Qwen Code's usage logs, for both `T3Data.cs` and `TokenData.cs` |
| `WidgetWindow.cs` | The widget's layout, menu, dragging, the local Qwen section, and staying on the desktop |
| `UsageWindow.cs` | The token usage pop-out: totals, a 14-day trend, and provider and per-agent breakdowns |
| `TrayIcon.cs` | The dog by the clock: image, dot, hover text and clicks, including local Qwen's state |
| `Dog.cs` | Pixel art and animation for the four breeds |
| `Ui.cs` | Labels, brushes and rounded corners shared by both windows |
| `Visuals.cs` | Gauges, working dots and confetti |
| `Theme.cs` | Colours for each theme, and which dog goes with it |
| `MenuStyle.cs` | The look of the right-click menu |
| `Settings.cs` | Loads and saves settings |
| `Updater.cs` | Finds, checks, installs and rolls back releases |
| `tests/T3Widget.Tests` | Automated tests, using made-up data in a temporary folder |

## Conventions

- Keep the widget's dependencies to `Microsoft.Data.Sqlite`. The test project also uses xUnit. WinForms is only there for the taskbar icon.
- The interface is built in C#, not XAML, apart from the menu template.
- Every theme is dark. That was the owner's choice, so don't add a light one.
- Solid amber (`Theme.Alert`) means "an agent needs you" and nothing else.
- Animations run a few times a second and must stop when Windows' **Animation effects** setting is off.
- New settings need a default, so files saved by older versions still load.
- Change `Topmost` through `SetTopmost`. Set directly, it does nothing while the desktop owns the window, even though the property reads as true.
- Don't take the focus for the menu when the widget is already active. It closes the menu.
- When background work queues interface updates, number them and draw only the newest. The dispatcher runs by priority, not queue order, so an older update can overtake a newer one.
- Interface text is short, in plain words and sentence case.

## Before you say it's done

The automated tests cover thread status, limits, token totals and the updater's checks and rollback. They don't cover the windows, so check those by hand and say what you did and didn't check:

- `dotnet test tests/T3Widget.Tests` passes. Add a test when you change something it covers.
- It builds with no warnings.
- You ran it and looked at it, in every theme if you changed how something looks.
- Status changes: try made-up data covering needs you, working, background task, finished, failed, stopped, settled, snoozed and subagent threads.
- Local Qwen changes: try made-up data covering active, idle, needs you, runs today and total, context usage and the local `strata` server, and confirm the section stays hidden when Qwen is absent and has no runs.
- Usage window changes: open it from the usage section and the menu, look at it in every theme, drag it and reopen to check the position sticks, let a scan finish and check the report settles on the finished totals rather than a half-read one, and close it with Escape and ×.
- Updater changes: try a good update, a wrong checksum, and a new version that fails to start.
- Menu changes: right-click the widget and the taskbar icon with a real mouse. Each menu must stay open, and close when you click elsewhere. Simulated clicks can pass when real ones fail, because they don't make the widget active.
- Window changes: with another window covering the widget, try left-clicking the taskbar icon and turning **Keep on top of other windows** on and off.
- CPU use stays at a few percent of one core.
- If you changed how the widget looks, refresh `docs/screenshot.png` with made-up data.
- `README.md`, `CHANGELOG.md` and these docs still match the code.
