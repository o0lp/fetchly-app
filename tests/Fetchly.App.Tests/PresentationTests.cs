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

    [TestMethod]
    public void PreparedResultsMaskSecretsInEveryDisplayedFieldBeforeTruncation()
    {
        using var scope = TestLogs.BeginScope();
        var body = new string('x', ResultPresentation.PreviewLimit - 3) + "hunter2";
        var detail = new string('y', ResultPresentation.DetailLimit - 3) + "hunter2";
        var prepared = ResultPresentation.Prepare(new TestResult("n hunter2", 200, 1, body,
            [new CheckResult("c hunter2", false, detail, "e hunter2", "r hunter2", "$.hunter2")], "x hunter2"), ["hunter2"]);
        var check = prepared.Checks.Single();
        var shown = string.Join('\n', prepared.Name, prepared.Error, prepared.Body, check.Name, check.Detail,
            check.Expected, check.Received, check.Path);
        shown.Contains("hun", StringComparison.Ordinal).IsEqualTo(false);
        check.Received!.IsEqualTo("r [redacted]");
        prepared.Passed.IsEqualTo(false);
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public void FormatsJsonWithAssertionPathsAndPreservesRawValues()
    {
        using var scope = TestLogs.BeginScope();
        const string compact = """{"big":12345678901234567890.10,"items":[{"id":1},[]],"text":"a\u00e9"}""";
        var lines = JsonPreview.Format(compact)!;
        string.Join(' ', lines.Select(line => line.Path).Where(path => path.Length > 0))
            .IsEqualTo("$ $.big $.items $.items[0] $.items[0].id $.items[1] $.text");
        var indented = JsonPreview.Indent(compact);
        indented.Replace("\n", "").Replace(" ", "").IsEqualTo(compact);
        JsonPreview.Indent("id={{petId}}").IsEqualTo("id={{petId}}");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public void ThemePreferenceRoundTripsAndToleratesMissingOrCorruptFiles()
    {
        using var scope = TestLogs.BeginScope();
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "nested", "settings.json");
        try
        {
            UiSettings.Load(path).Theme.IsEqualTo("");
            new UiSettings { Theme = "Petrol" }.Save(path);
            UiSettings.Load(path).Theme.IsEqualTo("Petrol");
            File.WriteAllText(path, "{broken");
            UiSettings.Load(path).Theme.IsEqualTo("");
            Path.IsPathRooted(UiSettings.DefaultPath).IsEqualTo(true);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        scope.Log.ThrowIfFailed();
    }
}
