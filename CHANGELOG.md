# Changelog

## 1.6.4 (2026-12-31)

- Fixed the token usage pop-out not opening again after being closed with Alt+F4 or from the taskbar.
- Fixed parts of the pop-out keeping the old colours after a theme change.
- The pop-out now counts archived threads, so archiving one no longer lowers the totals or the 14-day trend.
- Fixed the pop-out's progress count, and the wait of up to 10 seconds when it was reopened during a scan. If T3 Code's database can't be read, it says so instead of showing no data.
- Turning off Windows' **Animation effects** now stops the dog and the working dots without a restart.
- Local Qwen no longer says it needs you because of an archived or settled thread.
- A crash while saving can no longer wipe the widget's settings.
- Corrected the docs: the pop-out reads Claude's and Codex's usage from T3 Code's database, not from their session logs. The 1.6.0 notes below got this wrong.
- Added automated tests, which must pass before a release is published.

## 1.6.3 (2026-12-31)

- Fixed a session gauge reading "0% used" right after its window rolled over while another window of the same provider was used up: while a used-up window holds the provider back, every gauge now stays at **Limit reached** until the last used-up window resets.

## 1.6.2 (2026-12-31)

- When one of a provider's usage windows is used up, every gauge for that provider now shows **Limit reached** until the last used-up window resets, so a capped weekly limit can't read as spare session usage. Hovering a raised gauge says which window is holding things up and when tokens come back.

## 1.6.1 (2026-12-29)

- The widget draws a thin separator line between the providers' usage limits and the local Qwen Code section, so the two blocks don't run together.
- Fixed the token pop-out sometimes settling on a half-read report, which could leave Qwen's usage out of view.

## 1.6.0 (2026-12-29)

- Click the usage section, or choose **Token usage…** in the right-click menu, and a pop-out window opens with the token details: an all-provider total with a stacked bar and key, a 14-day trend, provider breakdowns and a row per agent splitting tokens into input, cache writes, cache reads, output and thinking, with exact numbers on hover.
- The pop-out reads Claude Code's, Codex's and Qwen Code's own session logs while it is open, matches them to T3 Code threads, fills in as files finish scanning and remembers where you put it. Escape or × closes it.
- The widget now records unexpected errors in `%LOCALAPPDATA%\T3Widget\crash.log` instead of vanishing without a trace, and the update clean-up step can no longer crash it.

## 1.5.0 (2026-12-29)

- Added local Qwen status in the widget, taskbar tooltip and quick-info menu: active, idle and ready states, running counts, today, total and failed run counts (including subagents), a context gauge while it works, and the last run time.
- Designated local Qwen (`Qwen Code`) as the project's coding agent in `AGENTS.md`, and updated the docs.
- Added local Qwen token burn tracking from Qwen Code's `usage\token-usage-*.jsonl` logs: today and all-time totals (`k`/`M`/`B`), a hover breakdown tooltip (input, cached, output, thinking, calls and API time), and today's burn in the Qwen summary line.
- Refreshed `docs/screenshot.png` to show the local Qwen section and token burn line, and updated `README.md`, `CONTRIBUTING.md`, `AGENTS.md` and `docs/how-it-works.md` to match the code.

## 1.4.1 (2026-12-27)

- Fixed the right-click menu on the widget closing as soon as it opened.
- Fixed the widget staying behind other windows when you left-click the taskbar icon.
- **Keep on top of other windows** now works right away instead of after a restart.
- Added documentation for users, contributors and coding agents.

## 1.4.0 (2026-12-27)

- Every theme is now dark. Charcoal replaces Daylight and keeps the Bernese.

## 1.3.0 (2026-12-27)

- Added a taskbar icon with a status dot, a hover summary and a quick-info menu. Left-click it to bring the widget forward for a few seconds.
- The exe has its own icon.

## 1.2.0 (2026-12-27)

- Four dogs, one for each theme, replace the cat.
- The dog gets a bone when a thread finishes.

## 1.1.0 (2026-12-27)

- Added themes, a pixel cat, confetti and block-style gauges.
- Added a mark for how much of a limit's time has passed, and a guess at when you'd run out.
- The right-click menu matches the theme.

## 1.0.0 (2026-12-27)

- First release: usage limits, reset times, thread status and automatic updates.
