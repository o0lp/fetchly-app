using System.Text;

namespace Fetchly.App.Core;

public static class ResultPresentation
{
    public const int PreviewLimit = 64 * 1024;
    public const int ReportLimit = 512 * 1024;

    public static string Redact(string text, IEnumerable<string> secrets)
    {
        foreach (var secret in secrets.Where(value => value.Length > 0).Distinct()
            .OrderByDescending(value => value.Length))
            text = text.Replace(secret, "[redacted]", StringComparison.Ordinal);
        return text;
    }

    public static void Append(StringBuilder report, TestResult result, IEnumerable<string> secrets)
    {
        var values = secrets.ToArray();
        report.AppendLine(Redact($"{(result.Passed ? "PASS" : "FAIL")}  {result.Name}  HTTP {result.StatusCode}  {result.DurationMs:F0} ms", values));
        foreach (var check in result.Checks)
            report.AppendLine(Redact($"  {(check.Passed ? "OK" : "FAIL")} {check.Name}: {check.Detail}", values));
        if (result.Error is not null) report.AppendLine(Redact($"  Error: {result.Error}", values));
        var displayBody = Redact(result.Body, values);
        report.AppendLine(displayBody.Length <= PreviewLimit
            ? displayBody
            : displayBody[..PreviewLimit] + "\n[Response preview truncated at 65536 characters.]");
        report.AppendLine(new string('-', 60));
        if (report.Length > ReportLimit)
        {
            report.Remove(0, report.Length - ReportLimit);
            report.Insert(0, "[Earlier output truncated to keep the desktop responsive.]\n");
        }
    }
}
