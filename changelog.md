# Changelog

## 0.2.0 (unreleased)

### Added

- Sign-in for a whole workspace or a single test: bearer token, Basic, API key and OAuth 2.0 client credentials.
- Form and multipart bodies, with file uploads from the project folder.
- Data tables that run a test once per row.
- Retries, a timeout, tags and an on/off switch for each test.
- A JSON schema check. Tests created from an API definition check the response against its schema.
- Import of Swagger 2.0 definitions and Postman 2.0 and 2.1 collections, and default values for OpenAPI server variables.
- HTML reports from the desktop app and the command line.
- Command-line options `--var`, `--tag`, `--test`, `--html` and `--list`.
- `FetchlyScenario.RunRowsAsync` for tests with a data table.
- UI tests that drive the desktop window without a display.

### Changed

- Projects are saved in format 4. Formats 1 to 3 still load. Older versions of the app cannot open a saved project.
- The JUnit report has a `skipped` count, and lists tests that are switched off.
- A cURL command with `-F` is imported as a multipart form instead of being rejected.
- The desktop app uses Avalonia 12, and the tests use Softly.Automation.

### Security

- YamlDotNet 18.1.2 replaces 16.3.0, which has a known high severity vulnerability (GHSA-r5w3-c3gf-w53h).
