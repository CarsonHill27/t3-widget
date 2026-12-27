# T3 Widget

A small Windows desktop widget for [T3 Code](https://github.com/pingdotgg/t3code). It shows how much of each agent's usage limit is gone, when the limit resets, and which threads are working, finished or waiting for you.

![The widget showing usage bars for Claude and Codex above a list of threads, with one highlighted because it needs input](docs/screenshot.png)

This is an unofficial project and isn't affiliated with T3 Code.

## Install

You need Windows 11, T3 Code, and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet publish -c Release -o app
.\app\T3Widget.exe
```

## Use

- Drag the widget to move it. It remembers where you put it.
- Click a thread to bring T3 Code forward.
- Right-click for **Keep on top of other windows**, **Start with Windows** and **Quit widget**.

A thread turns amber when an agent formally asks for input or approval. If an agent only ends its message with a question, the thread shows as finished.

Settled, snoozed and archived threads are hidden.

## How it works

The widget reads files T3 Code already keeps in `%USERPROFILE%\.t3` (or `T3CODE_HOME`, if you set it):

| Data | File | Checked |
| --- | --- | --- |
| Usage limits and reset times | `caches\*.json` | Every 2 seconds, but T3 Code itself only updates them now and then |
| Thread status | `userdata\statev2.sqlite` | Every 2 seconds |

It opens these files read-only, makes no network requests, and never touches your logins. Its own settings are in `%LOCALAPPDATA%\T3Widget`.

These files aren't a public API, so a T3 Code update may break the widget. It was built against T3 Code 0.1.18.
