namespace Fetchly.App.Core;

public interface ITestRunner
{
    Task<TestResult> RunAsync(ApiTest test, IReadOnlyDictionary<string, string> variables,
        CancellationToken token = default);
}
