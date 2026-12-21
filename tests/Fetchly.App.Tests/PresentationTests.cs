using System.Text;
using Fetchly.App.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Softly.Extensions;
using Softly.Logging;
using TestResult = Fetchly.App.Core.TestResult;

namespace Fetchly.App.Tests;

[TestClass]
public sealed class PresentationTests
{
    [TestMethod]
    public void MasksSecretsBeforePreviewTruncationAndHandlesOverlappingValues()
    {
        using var scope = TestLogs.BeginScope();
        var report = new StringBuilder();
        var body = new string('x', ResultPresentation.PreviewLimit - 3) + "private-token" + new string('x', 100);
        var result = new TestResult("Echo private-token", 200, 1, body,
            [new CheckResult("Text", true, "private-token")]);
        ResultPresentation.Append(report, result, ["private", "private-token"]);
        report.ToString().Contains("private", StringComparison.Ordinal).IsEqualTo(false);
        report.ToString().Contains("-token", StringComparison.Ordinal).IsEqualTo(false);
        report.ToString().Contains("truncated", StringComparison.Ordinal).IsEqualTo(true);
        ResultPresentation.Redact("abcdef abc", ["abc", "abcdef"]).IsEqualTo("[redacted] [redacted]");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public void BoundsAccumulatedOutputWithoutChangingResultChecks()
    {
        using var scope = TestLogs.BeginScope();
        var report = new StringBuilder();
        var result = new TestResult("Large body", 200, 1, new string('x', 100000),
            [new CheckResult("Status", true, "200")]);
        for (var index = 0; index < 12; index++)
            ResultPresentation.Append(report, result, []);
        report.Length.IsLessThanOrEqualTo(ResultPresentation.ReportLimit + 100);
        report.ToString().StartsWith("[Earlier output truncated", StringComparison.Ordinal).IsEqualTo(true);
        result.Body.Length.IsEqualTo(100000);
        result.Passed.IsEqualTo(true);
        scope.Log.ThrowIfFailed();
    }
}
