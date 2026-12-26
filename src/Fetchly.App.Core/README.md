# Fetchly.App.Core

Load API definitions from a `.fetchly.json` file at runtime, then run named API tests from MSTest, UI automation, or another .NET test framework. This executes the request and checks authored in Fetchly; it does not generate or require handwritten C# request code.

After the package is published, install it with:

```sh
dotnet add package Fetchly.App.Core
```

In MSTest, load the project once per test scenario, run the named API setup test, then read the captured values for UI automation:

```csharp
using Fetchly.App.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[TestClass]
public sealed class CheckoutUiTests
{
    private FetchlyScenario? api;
    private string orderId = "";

    [TestInitialize]
    public async Task SetUp()
    {
        api = await FetchlyScenario.LoadAsync(
            "tests/checkout-api.fetchly.json",
            environmentName: "QA",
            variableOverrides: new Dictionary<string, string>
            {
                ["token"] = Environment.GetEnvironmentVariable("FETCHLY_VAR_token")
                    ?? throw new InvalidOperationException("Set FETCHLY_VAR_token for this test run.")
            });

        var created = await api.RunAsync("Create a checkout order");
        Assert.IsTrue(created.Passed, created.Error ??
            string.Join(Environment.NewLine, created.Checks.Where(check => !check.Passed).Select(check => check.Detail)));
        orderId = api.GetVariable("orderId");
    }

    [TestCleanup]
    public void TearDown() => api?.Dispose();

    [TestMethod]
    public async Task CheckoutPageShowsThePreparedOrder()
    {
        await OpenCheckoutPageAsync(orderId);
        // Continue with the UI assertions; data setup remains in the Fetchly project.
    }

    private static Task OpenCheckoutPageAsync(string id) => Task.CompletedTask;
}
```

In Fetchly, configure a capture such as `orderId = $.id` on the “Create a checkout order” test. Later calls in the same `FetchlyScenario` can also use `{{orderId}}`. Use a separate scenario instance per parallel test to keep captured values isolated.

Select an environment by name. `FETCHLY_VAR_name` process variables and explicit `variableOverrides` are applied over project variables; `baseUrl` must be configured in the Fetchly environment. Explicit overrides win over process variables. Results redact process and explicit override values; `GetVariable` returns the original value for use in the test.

A test with a data table has one result per row, so run it with `RunRowsAsync`, which returns a list. The sign-in, retries and timeout of the project apply to both methods. A test that is switched off for collection runs still runs when you name it.

`RunAsync` returns the normal `TestResult`; assert `Passed` before using setup data. Missing tests, duplicate names, invalid configuration and unavailable variables throw an exception, so the MSTest case fails rather than silently continuing. Dispose the scenario after use.

The package uses the Fetchly App licence in `LICENSE.md`; dependencies keep their own licences, listed in `THIRD-PARTY-NOTICES.md`. If you provide a custom `ITestRunner`, that instance remains owned by your test code and is not disposed by `FetchlyScenario`.

The package can be built locally with `dotnet pack src/Fetchly.App.Core`. It is not published yet.
