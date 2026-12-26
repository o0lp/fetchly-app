using System.Text;

namespace Fetchly.App.Core;

public static class ResultPresentation
{
    public const int PreviewLimit = 64 * 1024;
    public const int ReportLimit = 512 * 1024;
    public const int DetailLimit = 2000;

    public static string Redact(string text, IEnumerable<string> secrets)
    {
        foreach (var secret in secrets.Where(value => value.Length > 0).Distinct()
            .OrderByDescending(value => value.Length))
            text = text.Replace(secret, "[redacted]", StringComparison.Ordinal);
        return text;
    }

    /// <summary>Returns a copy that is safe to keep and display: secrets masked first, then long text bounded.</summary>
    public static TestResult Prepare(TestResult result, IEnumerable<string> secrets)
    {
        var values = secrets.Concat(result.Secrets).ToArray();
        string? Clean(string? text)
        {
            if (text is null) return null;
            text = Redact(text, values);
            return text.Length <= DetailLimit ? text : text[..DetailLimit] + "...";
        }
        return result with
        {
            Name = Clean(result.Name)!,
            Error = Clean(result.Error),
            Body = PreviewBody(result.Body, values),
            Request = Clean(result.Request)!,
            Headers = result.Headers.Select(header => KeyValuePair.Create(header.Key, Clean(header.Value)!)).ToArray(),
            Captured = result.Captured.ToDictionary(pair => pair.Key, pair => Clean(pair.Value)!),
            Checks = result.Checks.Select(check => check with
            {
                Name = Clean(check.Name)!,
                Detail = Clean(check.Detail)!,
                Expected = Clean(check.Expected),
                Received = Clean(check.Received),
                Path = Clean(check.Path)
            }).ToArray()
        };
    }

    private static string PreviewBody(string body, IEnumerable<string> secrets)
    {
        var text = Redact(body, secrets);
        return text.Length <= PreviewLimit
            ? text
            : text[..PreviewLimit] + "\n[Response preview truncated at 65536 characters.]";
    }

    public static void Append(StringBuilder report, TestResult result, IEnumerable<string> secrets)
    {
        var values = secrets.ToArray();
        report.AppendLine(Redact($"{(result.Passed ? "PASS" : "FAIL")}  {result.Name}  HTTP {result.StatusCode}  {result.DurationMs:F0} ms", values));
        foreach (var check in result.Checks)
            report.AppendLine(Redact($"  {(check.Passed ? "OK" : "FAIL")} {check.Name}: {check.Detail}", values));
        if (result.Error is not null) report.AppendLine(Redact($"  Error: {result.Error}", values));
        report.AppendLine(PreviewBody(result.Body, values));
        report.AppendLine(new string('-', 60));
        if (report.Length > ReportLimit)
        {
            report.Remove(0, report.Length - ReportLimit);
            report.Insert(0, "[Earlier output truncated to keep the desktop responsive.]\n");
        }
    }
}
