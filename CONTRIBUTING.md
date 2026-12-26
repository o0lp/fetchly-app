# Contributing

You need the .NET 10 SDK or later, with the .NET 10 runtime. PowerShell 7 (`pwsh`) is needed for the bootstrap tests.

```shell
dotnet build Fetchly.App.sln -c Release
dotnet test Fetchly.App.sln -c Release --no-build
```

Warnings are errors. The tests need no network and no display.

After a change to the window, look at it as well. This keeps pictures from the UI tests in a folder that exists:

```shell
FETCHLY_SCREENSHOTS=/tmp/shots dotnet test tests/Fetchly.App.Desktop.Tests -c Release
```

After a change to the command line, the image or the action, run the steps of the `CLI tool, image & action` job in [ci.yml](.github/workflows/ci.yml).

Add an entry to [changelog.md](changelog.md) and update the README for anything a user can notice. [AGENTS.md](AGENTS.md) explains how the code is organized and which behavior must not change.
