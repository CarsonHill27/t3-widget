# Contributing

Bug reports, ideas and pull requests are welcome.

## Report a bug

[Open an issue](https://github.com/CarsonHill27/t3-widget/issues/new) with:

- what you expected and what happened
- the widget's version (right-click it to see) and your T3 Code version
- a screenshot if it helps. It will show your thread and project names, so cover anything private.

If the widget broke right after a T3 Code update, say so. It reads T3 Code's own files, and those can change without notice.

## Make a change

You need Windows 11, T3 Code and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

1. Fork the repo and make a branch.
2. Quit the widget if it's running, since only one runs at a time.
3. Build and run your version:

   ```powershell
   dotnet publish -c Release -o "$env:TEMP\t3widget-test"
   & "$env:TEMP\t3widget-test\T3Widget.exe"
   ```

4. Run the tests: `dotnet test tests/T3Widget.Tests`.
5. Add a line to [CHANGELOG.md](CHANGELOG.md) under "Unreleased".
6. Open a pull request that says what changed and how you checked it. Add a screenshot if it looks different.

If your change alters how the widget looks, refresh `docs/screenshot.png` with made-up thread and project data. When you check a change by hand, look at the local Qwen section too, or confirm it stays hidden when Qwen isn't set up and has no recorded runs.

Please leave `<Version>` in `T3Widget.csproj` alone. Raising it sends an update to everyone, so that happens separately.

[AGENTS.md](AGENTS.md) has a map of the code and the project's rules, and explains how local Qwen (`Qwen Code`, registered as `acpRegistry_qwen_code`) acts as the project's coding agent. [How it works](docs/how-it-works.md) covers the details. If you use a coding agent, it should pick up `AGENTS.md` or `CLAUDE.md` by itself.

### Add a theme or a dog

A theme is one entry in `Theme.cs`: a name, its colours and a breed. A new breed also needs its markings in `Dog.cs`, where each letter in the art is one pixel. Themes are dark only.

## Release (maintainer)

1. Try the build yourself. The updater only undoes a release that won't start, not one with bugs.
2. In `CHANGELOG.md`, move "Unreleased" under the new version and date.
3. Raise `<Version>` in `T3Widget.csproj`.
4. Push to `main`. GitHub Actions runs the tests, builds the exe and publishes the release.

Widgets check for updates about 30 seconds after they start and then every six hours. To fix a bad release, publish a higher version. Widgets never go back to a lower one.
