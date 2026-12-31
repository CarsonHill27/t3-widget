# T3 Widget

A small Windows desktop widget for [T3 Code](https://github.com/pingdotgg/t3code). It shows how much of each agent's usage limit is gone, when the limit resets, and which threads are working, finished or waiting for you. If you use local Qwen Code, it shows Qwen too: whether it's running, how many runs are active, runs today and in total, tokens burned today and all time, context usage while it works, and whether its local server is ready. A pixel dog acts it all out.

![The widget in its four themes: Midnight, Blossom, Matcha and Charcoal. Each shows a different pixel dog, usage gauges for Claude and Codex, a local Qwen Code section with its running count, context gauge and tokens burned, and a list of threads with one highlighted because it needs input](docs/screenshot.png)

This is an unofficial project and isn't affiliated with T3 Code.

## Install

You need Windows 11, T3 Code, and the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64).

1. Download [T3Widget.exe](https://github.com/CarsonHill27/t3-widget/releases/latest/download/T3Widget.exe).
2. Put it in a folder you'll keep, such as `%LOCALAPPDATA%\Programs\T3Widget`, and run it.

The exe isn't code-signed, so Windows may show "Windows protected your PC". Choose **More info**, then **Run anyway**, or build it yourself instead.

## Use

- Drag the widget to move it. It remembers where you put it.
- Click a thread to bring T3 Code forward.
- Click the usage section to open a token usage pop-out: where every provider's tokens went, per agent, over the last 14 days.
- Click the dog to pet it.
- Right-click for four dark themes (each with its own breed), **Token usage…**, **Show the dog**, **Show the taskbar icon**, **Keep on top of other windows**, **Start with Windows**, **Update automatically** and **Quit widget**.

A thread turns amber when an agent formally asks for input or approval. If an agent only ends its message with a question, the thread shows as finished.

Settled, snoozed and archived threads are hidden.

### The taskbar icon

The dog also sits by the clock. A coloured dot shows what's going on: amber when an agent needs you, red when a thread failed, blue while agents work and green when one has finished. Local Qwen counts too: its active or background runs turn the dot blue, and its pending requests turn it amber.

- Hover for a summary, which includes local Qwen's state and run counts when it's set up.
- Left-click to bring the widget in front of your windows for a few seconds.
- Right-click for usage, local Qwen's state, your latest threads and the settings.

Windows 11 may put the icon behind the **^** arrow at first. Drag it next to the clock to keep it in view.

### The dog

Midnight has a Shiba, Blossom a Samoyed, Matcha a beagle and Charcoal a Bernese.

| Dog | Meaning |
| --- | --- |
| Barking | An agent needs you |
| Typing | Agents are working |
| Has a bone, with confetti | A thread just finished |
| Asleep | Nothing is running |

### The gauges

The small mark under each gauge shows how much of that limit's time has passed. If the blocks have gone past the mark, you're using it faster than an even pace. "Out by 7:39 PM?" is the widget's guess at when you'd run out if you keep using it at the same average rate.

Animations stop if you turn off **Animation effects** in Windows' accessibility settings.

### Local Qwen

If you use Qwen Code through T3 Code, the widget shows its state too. The section only appears when Qwen Code is configured in T3 Code or has recorded runs, and stays hidden otherwise.

It shows the current state — `1 needs you` or `N need you`, `N running`, `N background`, `Ready` while the local `strata` server runs, or `Idle` — the model in use, a context gauge while Qwen is in use (red at 90% or more), today's and total run counts with subagents included, failed runs today, when it last ran, and tokens burned today and all time (hover for the input, cached, output, thinking, call count and API time breakdown).

Local Qwen also appears in the taskbar icon's hover text and quick-info menu, and its runs and pending requests count for the status dot and the dog.

### Token usage

Click the usage section — or **Token usage…** in the right-click menu — and a pop-out opens with what's behind the gauges: an all-provider total with a stacked bar and key, a 14-day trend, a row per provider, and a row per agent splitting its tokens into input, cache writes, cache reads, output and thinking. Hover a row for exact numbers, call counts and API time.

It reads the usage T3 Code records for each turn, plus Qwen Code's own usage logs, while the pop-out is open. Archived threads count too; deleted ones don't, apart from Qwen's share of the totals. It remembers where you put it. Escape or × closes it.

## How it works

The widget reads files T3 Code already keeps in `%USERPROFILE%\.t3` (or `T3CODE_HOME`, if you set it):

| Data | File | Checked |
| --- | --- | --- |
| Usage limits and reset times | `caches\*.json` | Every 2 seconds, but T3 Code itself only updates them now and then |
| Thread status | `userdata\statev2.sqlite` | Every 2 seconds |
| Local Qwen status | `caches\*.json`, `userdata\statev2.sqlite` and the local `strata` process | Every 2 seconds, and only when Qwen is configured, has run or has token logs |
| Local Qwen token burn | `%USERPROFILE%\.qwen\usage\token-usage-*.jsonl` (or `QWEN_HOME`) | Every 2 seconds, re-reading only files that changed |
| Token usage per agent | `userdata\statev2.sqlite`, and Qwen Code's usage logs | Every 10 seconds, only while the token usage pop-out is open |

It opens these files read-only and never touches your logins. The only thing it goes online for is updates. Its own settings are in `%LOCALAPPDATA%\T3Widget`.

These files aren't a public API, so a T3 Code update may break the widget. It was built against T3 Code 0.1.18. [How it works](docs/how-it-works.md) has the details.

## Updates

The widget looks for a new release on this page shortly after it starts and every six hours. It downloads the new exe, checks it against the checksum GitHub publishes, swaps it in and restarts. If the new version doesn't start, it goes back to the old one. To stop this, right-click the widget and turn off **Update automatically**.

## If something's wrong

| Problem | Try this |
| --- | --- |
| Windows asks for .NET when you open it | Install the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64) |
| Nothing happens when you open it | It may already be running behind your other windows. Look for the dog by the clock or behind the **^** arrow |
| "No usage limits found" | This only appears when the widget finds neither usage limits nor local Qwen. Open T3 Code and look at your usage there once |
| Usage looks out of date | T3 Code decides when to check it. The bottom line shows how old it is |
| "Can't read T3 Code's data" | A T3 Code update may have changed its files. [Open an issue](https://github.com/CarsonHill27/t3-widget/issues/new) with both version numbers |

## Uninstall

1. Right-click the widget and turn off **Start with Windows**.
2. Choose **Quit widget**.
3. Delete `T3Widget.exe` and the `%LOCALAPPDATA%\T3Widget` folder.

## Build it yourself

With the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0):

```powershell
dotnet publish -c Release -o app
.\app\T3Widget.exe
```

## Contribute

See [CONTRIBUTING.md](CONTRIBUTING.md) to report a bug, make a change or publish a release. Changes in each version are in the [changelog](CHANGELOG.md). Coding agents should start with [AGENTS.md](AGENTS.md).

## License

[MIT](LICENSE)
