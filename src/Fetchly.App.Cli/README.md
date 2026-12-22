# Fetchly CLI

Runs API test collections saved by [Fetchly App](https://github.com/o0lp/fetchly-app).

```sh
fetchly pets.fetchly.json --env Staging --junit results.xml --bail
```

- `--env <name>`: environment to use (default: Default)
- `--junit <path>`: write a JUnit XML report
- `--bail`: stop after the first failed test

Supply secrets as `FETCHLY_VAR_name` environment variables. Their values are masked in output.

Exit codes: 0 when every test passed, 1 when a test failed, 2 when the run could not start or was cancelled.

Free for noncommercial use and small companies; larger companies need a commercial licence. See `LICENSE.md` in this package.
