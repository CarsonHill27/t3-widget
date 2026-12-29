# Changelog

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
