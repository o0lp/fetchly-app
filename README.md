# Fetchly App

A lightweight, cross-platform Avalonia desktop studio for API QA. Import an OpenAPI definition or a Postman collection, turn operations into editable test cases, and run them from the desktop or in CI, using **Fetchly** for HTTP execution and **Softly** for assertions. No browser runtime, backend service, or database is required.

## Build and run

Install the .NET 10 SDK (or a newer SDK capable of targeting .NET 10). PowerShell 7 (`pwsh`) is also needed to run the legacy bootstrap regression tests, but not to build or run the desktop app. Desktop targets Windows, macOS and Linux through Avalonia; Linux needs its normal X11/native desktop libraries. Windows startup is verified during development; other platforms need their own desktop smoke checks.

Restore uses the published [Fetchly 1.1.0](https://www.nuget.org/packages/Fetchly/1.1.0) package from nuget.org. `NuGet.Config` maps packages to nuget.org and keeps the package cache in the ignored `.dependencies/nuget` directory by default. An absolute `NUGET_PACKAGES` value overrides the cache location. No local Fetchly package preparation is needed.

```powershell
dotnet restore .\Fetchly.App.sln
dotnet build .\Fetchly.App.sln -c Release --no-restore
dotnet test .\Fetchly.App.sln -c Release --no-build
dotnet run --project .\src\Fetchly.App.Desktop -c Release --no-build
```

Portable self-contained builds can be created with `dotnet publish` and an appropriate RID, for example `-r win-x64 --self-contained`. Packaging, signing, installers and automatic updates are not included.

## Author and run a collection

1. **Import API** opens both import options: **Choose a file** accepts local OpenAPI or Swagger 2.0 JSON/YAML and Postman collections, and **Import URL** accepts a direct HTTP(S) definition, or the limited Scalar HTML form described below. Importing a definition replaces the workspace after confirming unsaved changes. **Add as test** in the same menu turns a pasted cURL command into a test without replacing anything.
2. In the **Operations** tab, filter the list, select an operation and choose **Create test** (or double-click it). The **Tests** tab lists the collection with the latest outcome of each test. Path placeholders become variables, for example `/pets/{petId}` becomes `{{baseUrl}}/pets/{{petId}}`. Required parameters are listed for reference, not populated automatically.
3. Edit the method, full URL (including query string), headers and optional body. JSON examples from `requestBody.content.application/json.example` are copied when present, preserving JSON value types; otherwise the body is generated from the `application/json` schema when possible. The initial expected status is the lowest explicitly documented 2xx response, or 200 when absent. JSON examples are indented when copied. Headers use one `Name: value` pair per line; body content defaults to JSON but Content-Type can be changed. When the definition has a JSON schema for that response, the new test also gets a **Matches the API definition** check. See [request bodies](#request-bodies) for forms and uploads, and [sign-in](#sign-in) for the **Auth** tab.
4. In **Environment**, set the base URL and shared `name=value` variables. **+ Add** creates a named environment, such as Staging, whose base URL and variables override those of Default; switch with the picker above the test list. The selection is not saved, so projects open in Default. Use private overrides for credentials; these are memory-only and cleared when switching workspaces. Process variables named `FETCHLY_VAR_name` also override shared variables. Private overrides take precedence; `baseUrl` is reserved for the base-URL field. Names are case-sensitive.
5. In **Checks**, configure the always-on expected status and maximum duration, plus the optional legacy text and JSON-value fields. Add any number of named checks with **+ Add check**; select a check to edit it, duplicate it, remove it or move it up/down. Types include status, duration, case-sensitive response text, JSON equality, existence, absence, type, contained text, regular-expression match, minimum, maximum, length and [JSON schema](#json-schema-checks), and header equality, contained text and existence. Expected values can use `{{variables}}`. JSON paths support `$`, dotted property names and zero-based array indexes (`$.items[0].id`), and quoted names (`$['any name']`). Equality expects valid JSON (`42`, `true`, `null`, `"ready"`, arrays or objects); type expects `object`, `array`, `string`, `number`, `boolean` or `null`. A missing path is distinct from a present JSON null. Invalid JSON fails every JSON check, including absence.
6. **Run test** or **Run collection** explicitly sends requests. The whole selection is checked for request and assertion configuration errors before the first request. Collections run from top to bottom (right-click a test to move it) and continue after failed HTTP assertions. **Cancel run** cancels the current request and stops subsequent ones. Each check has an independent result; all must pass. The results pane lists failures first with expected and received values, and highlights the matching line of a JSON response. Results are marked when the test or environment changed after the run.
7. **Save** stores the collection as a portable `.fetchly.json` file suitable for team version control. Responses and private overrides are never saved. Version 1, 2 and 3 projects load with their checks intact; saving upgrades them to version 4, which older app versions cannot read. Unknown future versions are rejected. **Open**, duplication and deletion support everyday collection maintenance.

8. **Report** saves the latest results as one HTML file or as JUnit XML.

### Sign-in

The **Auth** tab sets how a test signs in. **Inherit from workspace**, the default, uses the **Workspace sign-in** in the Environment tab, so a whole collection needs one setting. A test with its own `Authorization` header does not use the inherited sign-in.

| Type | What is sent |
|---|---|
| Bearer token | `Authorization: Bearer ...` |
| Basic | `Authorization: Basic ...` from a username and password |
| API key | A header or query parameter that you name |
| OAuth 2.0 client credentials | A token requested from the token URL, reused until it expires |

These settings are saved as plain text. Write `{{token}}` and provide the value as a private override or `FETCHLY_VAR_token`. The values that sign a request in, including issued tokens, are masked in results. Sign-in flows that need a browser, such as the authorization code flow, are not supported.

### Request bodies

Choose the type above the body. **JSON or text** sends the text as it is. **Form** and **Multipart form** take one `name=value` field per line. A multipart field uploads a file with `file=@pets.csv` or `file=@pets.csv;type=text/csv`. The file must be in the folder of the saved project or below it, so a project that you received cannot send other files from your computer. Files are limited to 50 MiB.

### Data tables, retries and tags

In the **Options** tab:

- **Data table** runs a test once per row. The first row names the variables, for example `petId,expected`. Values are separated by commas, and quotes hold a value that contains one. Every row has its own result, and all must pass. Captures come from the last row.
- **Retries** repeats a failed test, for systems that need a moment to become consistent. The result shows how often the request was sent. A retry sends the same request again, also when it changes data.
- **Timeout** limits one request, including its token request. The default is 30 seconds.
- **Tags** group tests. The list filter finds them, and the command line can run them with `--tag`.
- **Include in collection runs** switches a test off without deleting it. Reports list it as skipped.

### JSON schema checks

The **JSON schema** check compares a value with a schema and reports the path of each difference. Tests created from an API definition get one from the response schema. It supports the keywords of OpenAPI 3.0, 3.1 and JSON Schema 2020-12, except `unevaluatedProperties`, `unevaluatedItems`, dynamic references and references to other files. A schema with an unknown or unsupported keyword is rejected before anything is sent, because ignoring it could pass a wrong response. When an imported response schema is not supported or exceeds 64 KiB, the test is created without this check. The formats `date-time`, `date`, `uuid`, `email`, `uri`, `ipv4` and `ipv6` are checked. Other formats are not.

### Postman collections

Collections in format 2.0 and 2.1 are imported with their folders, variables, headers, bodies and sign-in. Folder names become tags. Variable names are changed to letters, digits and underscores. Saved passwords and tokens are replaced by variables such as `{{token}}`, which you set as private overrides. Literal credentials in headers, URLs, bodies and variables are kept, so check those before you share the project. Scripts are never run or converted, except that an expected status in a test script is used. After an import, the status line lists what needs attention.

### Chain requests

In **Captures**, keep values from a response for later tests, one per line:

```text
petId = $.id
session = header X-Session
```

Later tests use them as `{{petId}}`. A missing or null value fails the capturing test. Captured values take precedence over every other variable, stay in memory only, and are cleared by the next collection run, an environment change or opening a project.

`{{$guid}}`, `{{$timestamp}}`, `{{$isoTimestamp}}` and `{{$randomInt}}` generate a new value on each use.

### cURL

**Copy cURL** copies the selected test as a command. Private, captured and generated values stay as `{{name}}` placeholders. Import understands POSIX shell quoting and common options. Form fields (`-F`) become a multipart form. Pipes, data read from files, cookie files and unknown options are rejected. `-k` and `-L` are accepted but have no effect: certificates are still verified and redirects are not followed.

Keyboard shortcuts (use Command on macOS): `Ctrl+Enter` runs the test, `Ctrl+Shift+Enter` runs the collection, `Ctrl+S` saves, `Ctrl+Shift+S` saves as and `Ctrl+O` opens.

Start with `examples/pets.openapi.yaml`. It is only an import example; requests are never sent automatically. Use a disposable test environment before running any operation that modifies data.

## Run from the command line or CI

```powershell
dotnet run --project .\src\Fetchly.App.Cli -- .\pets.fetchly.json --env Staging --junit results.xml --bail
```

| Option | Effect |
|---|---|
| `--env <name>` | Uses an environment |
| `--var <name=value>` | Sets a variable, including `baseUrl`. Can be repeated |
| `--tag <tag>`, `--test <name>` | Runs the tests with that tag or name. Both can be repeated |
| `--junit <path>`, `--html <path>` | Writes a report |
| `--bail` | Stops at the first failed test |
| `--list` | Shows the selected tests without sending anything |

A tag or name that matches no test is an error. A selected test that needs a value captured by another test needs that test in the selection too. Supply secrets as `FETCHLY_VAR_name` process variables. The exit code is 0 when every test passed, 1 when a test failed, and 2 when the collection could not run or was cancelled.

The runner can also be packed as a .NET tool or built as a container image. Neither is published yet.

```sh
dotnet pack src/Fetchly.App.Cli -c Release -o artifacts/cli
dotnet tool install Fetchly.Cli --tool-path artifacts/tool --source "$PWD/artifacts/cli"
artifacts/tool/fetchly pets.fetchly.json

docker build -t fetchly-cli .
docker run --rm -v "$PWD:/work" -e FETCHLY_VAR_token fetchly-cli pets.fetchly.json
```

The container runs as a non-root user. To write a JUnit report into a mounted folder, add `--user "$(id -u):$(id -g)"`.

### GitHub Actions

```yaml
- uses: actions/checkout@v7
- uses: o0lp/fetchly-app@main # pin a release tag or commit in real use
  with:
    project: tests/pets.fetchly.json
    environment: Staging
    junit: results.xml
  env:
    FETCHLY_VAR_token: ${{ secrets.API_TOKEN }}
```

The action builds the runner from source on each run and installs the .NET 10 SDK. Set `bail: true` to stop at the first failed test.

Other CI systems can run the tool or image and collect the JUnit report.

## Use Fetchly definitions from C# UI tests

The `Fetchly.App.Core` library loads a saved `.fetchly.json` project at runtime. A C# test can run a named API setup test and read its response captures for browser or desktop UI automation, without recreating the HTTP calls in C#.

```csharp
using var api = await FetchlyScenario.LoadAsync("tests/checkout.fetchly.json", "QA");
var setup = await api.RunAsync("Create checkout");
Assert.IsTrue(setup.Passed, setup.Error);
var checkoutId = api.GetVariable("checkoutId");
await OpenCheckoutUiAsync(checkoutId);
```

See [`src/Fetchly.App.Core/README.md`](src/Fetchly.App.Core/README.md) for a complete MSTest example, variables and parallel test guidance. `Fetchly.App.Core` can be packed locally with `dotnet pack src/Fetchly.App.Core`; it is not published on NuGet yet.

## Themes

Choose a theme from the picker in the header: **Graphite** (dark, amber; the default), **Cobalt** (light, blue) or **Petrol** (dark teal, coral). It applies immediately and is remembered per user in `Fetchly/settings.json` under the user's application-data folder (`%APPDATA%` on Windows, `~/.config` on Linux). It is never written to project files.

## Import support and limits

- OpenAPI **3.0.x and 3.1.x** and Swagger **2.0** operation discovery, root server URL with the default values of its variables, path/operation parameters, local JSON-pointer references encountered during operation discovery, tags, summaries and explicit JSON body examples.
- Scalar is a documentation renderer, not a schema format. HTML import recognizes exactly one `<script id="api-reference" data-url="...">` pointing to a same-origin HTTP(S) definition. JavaScript configuration, embedded specs, other renderers, multiple definitions and cross-origin references require importing the underlying OpenAPI URL explicitly. No scripts are executed.
- Definitions are limited to 5 MiB and nesting to 64 levels. YAML aliases are rejected. External references required for discovered operations are rejected; bundle such documents first. External schema references are not fetched. Generated request bodies are limited to 8 levels and 500 values; a schema that cannot be used leaves the body empty.
- Operation-specific servers, security-scheme automation, OAuth flows that need a browser, pre/post scripts, load testing and multi-user live collaboration are not implemented. Parameter serialization remains explicit request authoring. Projects can be shared through Git.
- Redirects are rejected for documentation import and not followed for test execution. Supply the final definition URL. Test responses are buffered up to 5 MiB and each request has the timeout of its test, 30 seconds by default. The maximum duration is an assertion, not a network timeout.
- Assertions inspect the complete bounded response. The UI previews up to 65,536 response characters per test and retains roughly 524,288 response characters across the collection, releasing older bodies with an explicit notice.

## Credential boundaries

Projects are plain text. Never put real secrets in shared variables, literal headers, URLs, bodies or check names and expectations before saving. Use a variable such as `{{token}}` in the **Auth** tab and provide `token` as a private override or `FETCHLY_VAR_token`. HTTP(S) URLs with embedded username/password are rejected. Cookies, default OS credentials and redirects are disabled on the app-owned HTTP clients; normal TLS certificate validation stays enabled.

Private override entry is masked by default and can be revealed for editing; masking is not encryption. Private override values and `FETCHLY_VAR_` values are redacted from visible results/errors, including check diagnostics, before truncation. This is best-effort exact-value masking, not a guarantee against encoded, transformed or third-party secrets echoed by a server. Captured values are not masked, so avoid showing captured tokens on shared screens or in reports. Responses can contain sensitive data: avoid copying them into shared systems without review. Imports never execute scripts or send test requests. Local/private API URLs are intentionally supported; import only trusted definitions and review the destination before pressing Run.

## Development

- `src/Fetchly.App.Core`: portable project model, bounded OpenAPI/Scalar importer, atomic save/load and Fetchly/Softly execution adapter.
- `src/Fetchly.App.Desktop`: Avalonia desktop UI, native local file dialogs, editing, cancellation, project lifecycle and result display.
- `src/Fetchly.App.Cli`: command-line collection runner with JUnit output. CI packs it, builds its image and runs both, plus the GitHub Action, against a local server.
- `tests/Fetchly.App.Tests`: MSTest tests built on [`Softly.Automation.MSTest`](https://www.nuget.org/packages/Softly.Automation.MSTest). Each class inherits `SoftlyTest`, which gives every test its own Softly log and fails the test at the end when an assertion failed. HTTP handlers are deterministic in-memory fixtures; tests do not depend on public APIs.
- `tests/Fetchly.App.Desktop.Tests`: drives the real window without a display. Set `FETCHLY_SCREENSHOTS` to a folder to keep pictures of it.
- `scripts/Prepare-Fetchly.ps1`: legacy 0.1.0 source/package preparation with cache identity safeguards, retained with its regression tests. It is not used to restore the current app.

`dotnet run --project .\src\Fetchly.App.Desktop -- --smoke-test` opens the actual desktop window, reports successful initialization and closes it. It requires a graphical desktop session. It is not a substitute for interactive UX checks.

The CI definition builds and tests on Windows, Ubuntu and macOS, including the desktop UI tests, and smoke-starts the Windows desktop. Its `Build & test (ubuntu-latest)`, `Build & test (windows-latest)` and `Pack & validate` job names match the repository's required status checks. Packaging runs next to the platform builds, because GitHub counts a required job that is skipped as passed. It publishes a framework-dependent Windows x64 desktop, verifies its startup/shutdown and uploads `Fetchly.App-win-x64.zip` (requires the .NET 10 runtime). CI runs on pull requests, pushes to `main` and manual dispatch, not duplicate feature-branch pushes; newer runs cancel superseded runs for the same PR/ref. Its remote results are not assumed to have run until the workflow is actually executed. Dependencies and package caches stay inside the ignored `.dependencies` directory.

### Dependency provenance

The app pins package ID `Fetchly` to version `1.1.0` from nuget.org. The legacy 0.1.0 bootstrap is retained only for its historical cache-conflict safeguards; its local feed is not a source for the current app.

See [CONTRIBUTING.md](CONTRIBUTING.md) for the checks to run, [changelog.md](changelog.md) for what changed, and [SECURITY.md](SECURITY.md) to report a vulnerability.

## Licence

Free for individuals, students, noncommercial organizations and companies with fewer than 100 people and less than 1,000,000 USD annual revenue (2019 dollars). Other companies need a commercial licence. See [LICENSE.md](LICENSE.md) for the terms. The separate Fetchly library is MIT licensed.

Product and distribution recommendations are tracked in [docs/monetization-and-distribution.md](docs/monetization-and-distribution.md).
