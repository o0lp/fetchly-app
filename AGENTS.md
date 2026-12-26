# Agent instructions

For any coding agent that works in this repository. `CLAUDE.md` and `.github/copilot-instructions.md` point here, so change the rules in this file.

## What this is

Fetchly App is an API testing tool: a desktop app, a command-line runner and a library that share one engine.

- `src/Fetchly.App.Core`: the engine. Projects, imports, execution, checks and reports. No user interface code.
- `src/Fetchly.App.Cli`: the `fetchly` command, also used by `Dockerfile` and `action.yml`.
- `src/Fetchly.App.Desktop`: the Avalonia app. The window is built in C#, not XAML.
- `tests/Fetchly.App.Tests`: engine and command-line tests. `tests/Fetchly.App.Desktop.Tests`: UI tests without a display.

## Rules

- **A run must never look better than it was.** Reject what cannot be checked, instead of ignoring it. Report retries and skipped tests.
- **Never show a secret.** Pass results through `ResultPresentation.Prepare` before showing or saving them. Do not put header values, credentials or token responses in messages.
- **Treat a project or import as untrusted.** Do not run scripts from it, follow links in it, or read files outside the project folder.
- **Do not break saved projects or pipelines.** Old project files must load. Exit codes, options, check names and `{{variables}}` are a contract. Raise `ApiProject.CurrentFormat` when an older app would misread a new setting.
- Put behavior in Core, so that the desktop app and the command line do the same.
- Give every input an automation name. Screen readers and the UI tests use it.
- Use the published `Softly.Automation.MSTest` package in tests. Test classes inherit `SoftlyTest`. Do not use the network.
- The CI job names `Build & test (ubuntu-latest)`, `Build & test (windows-latest)` and `Pack & validate` are required by the branch rules. Do not rename them.
- Keep the Avalonia packages on one version.

## Before finishing a change

Run the checks in [CONTRIBUTING.md](CONTRIBUTING.md), and add a test for each fix.

For every pull request, compare the README, the package READMEs, `docs/`, `changelog.md`, `CONTRIBUTING.md` and this file with the code. Fix what is stale, and summarize this in the pull request. Say what you could not verify.
