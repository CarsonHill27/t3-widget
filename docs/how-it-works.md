# How it works

T3 Widget has no server and no account. Every two seconds it reads a few files T3 Code keeps on your PC, and it redraws if something changed. These notes cover version 1.6.3.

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

When one of a provider's windows is used up, every other gauge for that provider shows **Limit reached** too, until the last used-up window resets — a capped weekly limit never reads as spare session usage. This also covers a window whose reset time has passed but T3 Code hasn't rechecked yet — while another window is used up, it shows **Limit reached** rather than the 0% above. The raised gauges' tooltips name the window that's holding things up and when tokens come back. The subline still gives one "out until" time per provider, worked out from the used-up windows alone.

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
- **Server readiness.** The widget checks for a local `strata` process when Qwen is configured, has run or has token logs.
- **Token burn,** from `%USERPROFILE%\.qwen\usage\token-usage-*.jsonl` (or `QWEN_HOME`; when `T3CODE_HOME` is set without `QWEN_HOME`, it looks in `<T3CODE_HOME>\.qwen` so test data stays isolated). Files are opened read-only with `FileShare.ReadWrite | FileShare.Delete` and cached per `(LastWriteTimeUtc, Length)` as daily buckets (`localDate`, falling back to `timestamp`). Blank or half-written trailing lines are skipped, and `totalTokens` falls back to `inputTokens + outputTokens`.

The state label is the first match of: `1 needs you` or `N need you` (pending requests), `N running` (active runs), `N background` (background tasks), `Ready` (the `strata` process exists), or `Idle`.

The context gauge only appears while Qwen is in use — active runs, background tasks or needs you — and turns red (`Theme.Bad`) at 90% or more. When Qwen needs you, the section's status text uses the warning colour; the solid amber block stays reserved for thread rows. The runs line shows today's, total and failed-today counts, and the last-run time reads "Active now" while runs are active, or the time since the last run. When token logs have entries, a burn line underneath shows today's and all-time totals (`k`, `M` and `B`), with a hover tooltip listing input, cached, output, thinking, call counts and API time today.

The taskbar icon and the dog react to Qwen too: `LocalQwen.NeedsYou` sets the badge amber, active runs and background tasks set it blue, and `LocalQwen.InUse` keeps the dog awake. The dog's mood follows the same rules as threads: needs you means barking, a run means typing. The tray tooltip and quick-info menu add a Qwen line such as "2 running, 12 today, 15.8M tok", or "no runs yet" before the first run (Windows drops whole tooltip lines that would exceed 127 characters).

The database is opened once per refresh — read-only, with pooling off — and shared with the thread reads above. The whole section is hidden when Qwen isn't configured, has no recorded runs and has no token logs, so users without it see no change.

## Token usage

The token usage pop-out — click the usage section, or **Token usage…** in the menu — reads the agents' own session logs and matches them to threads. It only scans while the window is open, every 10 seconds and on demand, and re-reads a file only when its timestamp or size changes. Files are opened read-only with `FileShare.ReadWrite | FileShare.Delete`; a locked or half-written file keeps its last good totals, and a line that fails to parse is skipped.

Threads map to sessions through `nativeThreadRef.nativeId` in `orchestration_v2_projection_provider_threads.payload_json`. Claude and Codex keep one log per session, so a file counts for at most one thread. Qwen's usage files hold many sessions, told apart by `sessionId`; sessions that map to no thread still count towards Qwen's total.

| Provider | Logs | What counts |
| --- | --- | --- |
| Claude Code | `%USERPROFILE%\.claude\projects\**\*.jsonl` | `assistant` lines' `message.usage`: `input_tokens` is fresh input, cache writes and reads are separate fields, and thinking is part of `output_tokens` |
| Codex | `%USERPROFILE%\.codex\sessions\rollout-*.jsonl` | `token_count` events' `last_token_usage`: cached input sits inside `input_tokens`, so fresh input subtracts `cached_input_tokens`, and reasoning is part of output |
| Qwen Code | `%USERPROFILE%\.qwen\usage\token-usage-*.jsonl` | Cached tokens sit inside `inputTokens` and thinking inside `outputTokens`; `apiDurationMs` adds API time |

The home folders follow the widget's usual rules: `T3CODE_HOME` moves test data to `<T3CODE_HOME>\.claude` and `<T3CODE_HOME>\.codex`, a cache entry's group key (`claude:home:…` or `codex:home:…`) wins over the profile folder, and `CODEX_HOME` is honoured for Codex. Days come from each line's `timestamp` in local time, with Qwen preferring its own `localDate`.

## Headline

The headline takes the first match in this list:

1. **T3 Code is closed**, when T3 Code's process isn't running.
2. **1 agent needs you** / **N agents need you** — threads with pending requests.
3. **Qwen needs you** / **N Qwen need you** — local Qwen's pending requests.
4. **1 agent working** / **N agents working** — working and background threads.
5. **Qwen running** / **N Qwen running** — local Qwen's active runs.
6. **1 thread failed** / **N threads failed**, then **1 thread finished** / **N threads finished** — only threads you haven't seen since their last run.
7. **All quiet**.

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
