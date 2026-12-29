# How it works

T3 Widget has no server and no account. Every two seconds it reads a few files T3 Code keeps on your PC, and it redraws if something changed.

T3 Code doesn't document these files, so all of this comes from looking at version 0.1.18. If an update breaks the widget, start here.

T3 Code's folder is `%USERPROFILE%\.t3`, or `T3CODE_HOME` if that's set.

## Usage limits

Each `caches\*.json` file describes one provider, such as Claude or Codex. The widget uses:

| Field | Use |
| --- | --- |
| `displayName` | The provider's name |
| `enabled` | Providers set to `false` are hidden |
| `usageLimits.checkedAt` | "Usage checked 4m ago" |
| `usageLimits.windows[]` | One gauge each: `label`, `usedPercent`, `resetsAt` and `windowDurationMins` |

Files without `usageLimits` are ignored. T3 Code decides when to refresh them, sometimes every ten minutes and sometimes over an hour apart. Once `resetsAt` has passed, the widget shows 0% until T3 Code checks again.

**Pace.** "Out by" assumes you keep using the limit at your average rate since the window began. It only appears if you'd run out before the reset, at least 20% is used, and at least a tenth of the window has passed.

## Threads

Threads come from the SQLite database `userdata\statev2.sqlite`. The widget opens it read-only and closes it after each read.

| Table | Use |
| --- | --- |
| `orchestration_v2_projection_threads` | Titles, and whether a thread is settled, snoozed, archived, already seen or a subagent |
| `orchestration_v2_projection_runs` | The status of each thread's latest run |
| `orchestration_v2_projection_runtime_requests` | Questions and approvals waiting for an answer |
| `orchestration_v2_projection_provider_threads` | Background tasks that are still going |
| `projection_projects` | Project names |

The first match in this list sets the status, following the order T3 Code uses in its sidebar:

1. **Needs you:** a request is `pending`. A subagent's request counts for the thread that started it.
2. **Working:** the latest run is `running`, `waiting`, `preparing`, `starting` or `queued`.
3. **Failed:** the latest run is `failed`.
4. **Background task running:** the run is over, but a background task isn't.
5. **Finished:** the latest run is `completed`.
6. **Stopped:** anything else, such as `interrupted` or `cancelled`.

Archived, deleted and settled threads are hidden, along with subagents and threads that have never run. Snoozed threads are hidden unless they need you.

An agent that ends its message with a question, without formally asking for input, counts as finished. T3 Code treats it the same way.

To tell whether T3 Code is open, the widget checks that the process in `userdata\server-runtime.json` is running.

## Local Qwen

The widget also shows the state of local Qwen Code, if you use it. It's worked out from the same files:

- **Cache metadata.** A `caches\*.json` file counts as Qwen when its `instanceId` or `displayName` contains "qwen", ignoring case. The widget reads its `displayName`, its `enabled` flag and its default model's `name` or `slug` (the first model marked `isDefault`, or the first one otherwise). An enabled entry wins over a disabled one.
- **Runs and context,** from `userdata\statev2.sqlite`:
  - Run counts come from `orchestration_v2_projection_runs`, skipping `rolled_back` runs and counting subagent runs too. A run counts as Qwen when its provider instance or selected model contains "qwen". Active runs are `running`, `waiting`, `preparing`, `starting` or `queued` on a thread that isn't deleted. "Today" and "failed today" use the local calendar day of `requested_at`.
  - Background tasks and context usage come from `orchestration_v2_projection_provider_threads`: a thread has a background task when its `pendingBackgroundTasks` list isn't empty and no run of it is active, and context usage comes from the newest active Qwen provider thread, falling back to the newest one with both values set.
  - "Needs you" counts pending requests in `orchestration_v2_projection_runtime_requests` on non-deleted threads whose latest non-rolled-back run is Qwen.
- **Server readiness.** The widget checks for a local `strata` process when Qwen is configured or has run. When nothing needs you and nothing is running, it shows "Ready" if the process exists and "Idle" if it doesn't.

The database is opened once per refresh — read-only, with pooling off — and shared with the thread reads above. The whole section is hidden when Qwen isn't configured and has no recorded runs, so users without it see no change.

## Staying on the desktop

The widget's window is owned by the Windows desktop and kept behind other windows, so that "Show desktop" shouldn't hide it. Restarting Explorer closes windows owned by the desktop, so the widget checks for that and opens itself again.

Being owned by the desktop has a catch: Windows ignores requests to bring the window in front of others, and reports success anyway. To come forward, for a click on the taskbar icon or **Keep on top of other windows**, the widget drops the desktop as its owner, changes its place and sets the owner again (`SetTopmost` in `WidgetWindow.cs`).

## The right-click menu

The widget and the taskbar icon open the same menu. From the taskbar icon, the menu has to take the focus, or clicking elsewhere wouldn't close it. Right-clicking the widget already makes the widget active, and if the menu took the focus as well, WPF would close it straight away. So `OpenMenu` only takes the focus when the widget isn't active.

## Updates

About 30 seconds after starting, and then every six hours, the widget asks GitHub for the latest release. If the version is higher than its own:

1. It downloads `T3Widget.exe` from this repo's releases.
2. It compares the file with the SHA-256 checksum GitHub lists, and stops if they differ or there isn't one.
3. It renames itself to `T3Widget.exe.old`, puts the new exe in its place and starts it.
4. The new version signals once it has loaded. If that doesn't happen within 30 seconds, the old exe goes back and that version is skipped from then on.

The checksum catches damaged or swapped files. It can't protect against someone who controls the GitHub account, because they could publish a release of their own.

The request to GitHub contains nothing about you or your threads. Like any web request, it does show GitHub your IP address.

## What it stores

| Where | What |
| --- | --- |
| `%LOCALAPPDATA%\T3Widget\settings.json` | Position, theme and menu choices |
| `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, value `T3Widget` | Only if **Start with Windows** is on |
