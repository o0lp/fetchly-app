# Fetchly App

A lightweight, cross-platform Avalonia desktop studio for API QA. Import an OpenAPI definition, turn operations into editable test cases, and run a collection using **Fetchly** for HTTP execution and **Softly** for assertions. No browser runtime, backend service, or database is required.

## Build and run

Install the .NET 10 SDK (or a newer SDK capable of targeting .NET 10), Git and PowerShell 7 (`pwsh`) for dependency preparation and bootstrap regression tests. The desktop app itself does not require PowerShell. Desktop targets Windows, macOS and Linux through Avalonia; Linux needs its normal X11/native desktop libraries. Windows startup is verified during development; other platforms need their own desktop smoke checks.

Fetchly 0.1.0 is developed alongside this app and is not assumed to be published. `NuGet.Config` deliberately resolves that package only from the ignored `.dependencies/packages` feed, never an unrelated public package with the same name.

If you have the Fetchly build artifact:

```powershell
pwsh .\scripts\Prepare-Fetchly.ps1 -PackagePath C:\artifacts\Fetchly.0.1.0.nupkg
```

Or build the package from an exact Fetchly source commit, without modifying its original checkout:

```powershell
pwsh .\scripts\Prepare-Fetchly.ps1 -SourceRepository https://github.com/o0lp/fetchly.git
```

`SourceRepository` can also be a local Git repository containing the commit. The script clones it into this app's ignored dependency directory, checks out the pinned immutable revision (overridable with `-Revision`), and packs the .NET 8 asset of `src/Fetchly/Fetchly.csproj` into the local feed. That asset is compatible with this .NET 10 app and avoids requiring the library's other SDK targets. It does not publish or trigger a release. See the dependency provenance section below for the validated revision.

Package identity is checked before updating the feed: preparation fails if a different `Fetchly 0.1.0` is already installed in the active package cache, or if that cached package is incomplete. Source builds and imported package snapshots are staged outside the feed until this check passes, then the checked artifact replaces the feed package. The default cache is `.dependencies/nuget`; an absolute `NUGET_PACKAGES` value overrides it for both preparation and NuGet restore. Existing caches are never silently deleted or replaced.

If preparation reports a cache conflict, use a fresh isolated package folder in the same shell for both preparation and restore:

```powershell
$env:NUGET_PACKAGES = Join-Path (Get-Location) ('.dependencies\nuget-' + [guid]::NewGuid().ToString('N'))
pwsh .\scripts\Prepare-Fetchly.ps1 -SourceRepository https://github.com/o0lp/fetchly.git
dotnet restore .\Fetchly.App.sln --force
```

Different unpublished builds can have the same package version, and even rebuilding the same source revision can produce byte-different package artifacts. The source pin is not a promise of byte-for-byte package reproducibility. Keep using the chosen `NUGET_PACKAGES` value for subsequent commands in that shell.

Then:

```powershell
dotnet restore .\Fetchly.App.sln
dotnet build .\Fetchly.App.sln -c Release --no-restore
dotnet test .\tests\Fetchly.App.Tests -c Release --no-build
dotnet run --project .\src\Fetchly.App.Desktop -c Release --no-build
```

Portable self-contained builds can be created with `dotnet publish` and an appropriate RID, for example `-r win-x64 --self-contained`. Packaging, signing, installers and automatic updates are not included.

## Author and run a collection

1. **Import file** accepts local OpenAPI JSON/YAML. **Import URL** accepts a direct HTTP(S) definition, or the limited Scalar HTML form described below. Import replaces the workspace after confirming unsaved changes.
2. Filter the operation list, select an operation and choose **Create test from operation**. Path placeholders become variables, for example `/pets/{petId}` becomes `{{baseUrl}}/pets/{{petId}}`. Required parameters are listed for reference, not populated automatically.
3. Edit the method, full URL (including query string), headers and optional body. JSON examples from `requestBody.content.application/json.example` are copied when present, preserving JSON value types. The initial expected status is the lowest explicitly documented 2xx response, or 200 when absent. Headers use one `Name: value` pair per line; body content defaults to JSON but Content-Type can be changed.
4. In **Environment**, set the base URL and shared `name=value` variables. Use private overrides for credentials; these are memory-only and cleared when switching workspaces. Process variables named `FETCHLY_VAR_name` also override shared variables. Private overrides take precedence; `baseUrl` is reserved for the base-URL field. Names are case-sensitive.
5. In **Assertions**, configure the always-on expected status and maximum duration, plus the optional legacy text and JSON-value fields. Add any number of named checks with **+ Check**; select a check to edit it, duplicate it, remove it or move it up/down. Types include status, duration, case-sensitive response text, JSON equality, existence, absence and type. JSON paths support `$`, dotted property names and zero-based array indexes: `$.items[0].id`. Equality expects valid JSON (`42`, `true`, `null`, `"ready"`, arrays or objects); type expects `object`, `array`, `string`, `number`, `boolean` or `null`. A missing path is distinct from a present JSON null. Invalid JSON fails every JSON check, including absence.
6. **Run selected** or **Run collection** explicitly sends requests. The whole selection is checked for request and assertion configuration errors before the first request. Collections run sequentially and continue after failed HTTP assertions. **Cancel run** cancels the current request and stops subsequent ones. Each check has an independent result; all must pass.
7. **Save project** stores the collection as a portable `.fetchly.json` file suitable for team version control. Responses and private overrides are never saved. Version 1 projects load with their original always-on status/duration and optional checks intact; saving upgrades them to version 2, which older app versions cannot read. Unknown future versions are rejected. **Open project**, duplication and deletion support everyday collection maintenance.

Start with `examples/pets.openapi.yaml`. It is only an import example; requests are never sent automatically. Use a disposable test environment before running any operation that modifies data.

## Import support and limits

- OpenAPI **3.0.x and 3.1.x** operation discovery, root server URL, path/operation parameters, local JSON-pointer references encountered during operation discovery, tags, summaries and explicit JSON body examples.
- Scalar is a documentation renderer, not a schema format. HTML import recognizes exactly one `<script id="api-reference" data-url="...">` pointing to a same-origin HTTP(S) definition. JavaScript configuration, embedded specs, other renderers, multiple definitions and cross-origin references require importing the underlying OpenAPI URL explicitly. No scripts are executed.
- Definitions are limited to 5 MiB and nesting to 64 levels. YAML aliases are rejected. External references required for discovered operations are rejected; bundle such documents first. Request/response schemas are not evaluated, external schema references are not fetched, and example payloads are not synthesized from schemas.
- Swagger 2.0, server-variable substitution, operation-specific servers, security-scheme automation, schema conformance checks, OAuth login/refresh, multipart editors, pre/post scripts, retries, load testing and multi-user live collaboration are not implemented. Parameter serialization and authentication remain explicit request authoring. Projects can be shared through Git.
- Redirects are rejected for documentation import and not followed for test execution. Supply the final definition URL. Test responses are buffered up to 5 MiB and requests have a 30-second deadline; the configurable duration is an assertion threshold, not a network timeout.
- Assertions inspect the complete bounded response. The UI previews up to 65,536 response characters per test and retains roughly 524,288 output characters per run, with explicit truncation notices.

## Credential boundaries

Projects are plain text. Never put real secrets in shared variables, literal headers, URLs, bodies or check names and expectations before saving. For bearer authentication use `Authorization: Bearer {{token}}` and provide `token` as a private override or `FETCHLY_VAR_token`. HTTP(S) URLs with embedded username/password are rejected. Cookies, default OS credentials and redirects are disabled on the app-owned HTTP clients; normal TLS certificate validation stays enabled.

Private override entry is masked by default and can be revealed for editing; masking is not encryption. Private override values and `FETCHLY_VAR_` values are redacted from visible results/errors, including check diagnostics, before truncation. This is best-effort exact-value masking, not a guarantee against encoded, transformed or third-party secrets echoed by a server. Responses can contain sensitive data: avoid copying them into shared systems without review. Imports never execute scripts or send test requests. Local/private API URLs are intentionally supported; import only trusted definitions and review the destination before pressing Run.

## Development

- `src/Fetchly.App.Core`: portable project model, bounded OpenAPI/Scalar importer, atomic save/load and Fetchly/Softly execution adapter.
- `src/Fetchly.App.Desktop`: Avalonia desktop UI, native local file dialogs, editing, cancellation, project lifecycle and result display.
- `tests/Fetchly.App.Tests`: MSTest runner with Softly assertions and explicit per-test `ThrowIfFailed()` finalization. HTTP handlers are deterministic in-memory fixtures; tests do not depend on public APIs.
- `scripts/Prepare-Fetchly.ps1`: reproducible package preparation into a repository-local feed; no absolute sibling project references.

`dotnet run --project .\src\Fetchly.App.Desktop -- --smoke-test` opens the actual desktop window, reports successful initialization and closes it. It requires a graphical desktop session. It is not a substitute for interactive UX checks.

The CI definition builds and tests on Windows, Ubuntu and macOS and smoke-starts the Windows desktop. Its `Build & test (ubuntu-latest)`, `Build & test (windows-latest)` and `Pack & validate` job names match the repository's required status checks. After all platform builds pass, packaging publishes a framework-dependent Windows x64 desktop, verifies its startup/shutdown and uploads `Fetchly.App-win-x64.zip` (requires the .NET 10 runtime). CI runs on pull requests, pushes to `main` and manual dispatch, not duplicate feature-branch pushes; newer runs cancel superseded runs for the same PR/ref. Its remote results are not assumed to have run until the workflow is actually executed. Dependencies and package caches stay inside the ignored `.dependencies` directory.

### Dependency provenance

The source workflow pins Fetchly commit `54fa9deb7ac6bcee745b8e180fbddc76907cb9f1` from [o0lp/fetchly#1](https://github.com/o0lp/fetchly/pull/1), a source change, **not** a published NuGet release. The app consumes package ID `Fetchly`, version `0.1.0`. Do not substitute a different package named Fetchly from another feed.