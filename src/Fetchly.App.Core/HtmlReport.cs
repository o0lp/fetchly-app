using System.Globalization;
using System.Net;
using System.Text;

namespace Fetchly.App.Core;

/// <summary>Creates a report as one HTML file, without scripts or links to other files.</summary>
public static class HtmlReport
{
    private const int BodyLimit = 20_000;
    private const string Style = """
        :root{color-scheme:light dark;--bg:#f6f7f9;--card:#fff;--text:#16191d;--muted:#5a636e;--line:#d9dee4;--pass:#0c7a43;--fail:#c4261d}
        @media(prefers-color-scheme:dark){:root{--bg:#161719;--card:#1f2124;--text:#eceded;--muted:#a3a8af;--line:#34383e;--pass:#5fce8c;--fail:#ff7468}}
        *{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--text);font:15px/1.5 system-ui,sans-serif}
        main{max-width:960px;margin:0 auto;padding:32px 16px}h1{margin:0;font-size:26px}h2{margin:28px 0 8px;font-size:17px}
        .muted{color:var(--muted)}.pass{color:var(--pass)}.fail{color:var(--fail)}
        .totals{display:flex;flex-wrap:wrap;gap:28px;margin:20px 0}.totals b{display:block;font-size:24px;line-height:1.2}
        details{background:var(--card);border:1px solid var(--line);border-radius:8px;margin:8px 0}
        summary{display:flex;gap:12px;padding:10px 14px;cursor:pointer}summary .name{flex:1;overflow-wrap:anywhere;font-weight:600}
        .content{padding:0 14px 14px;border-top:1px solid var(--line)}table{width:100%;border-collapse:collapse;margin:10px 0}
        th,td{padding:6px 8px 6px 0;text-align:left;vertical-align:top;border-bottom:1px solid var(--line);overflow-wrap:anywhere}
        pre,code{font:13px/1.5 ui-monospace,Consolas,monospace}pre{max-height:420px;overflow:auto;margin:8px 0 0;padding:10px;background:var(--bg);border-radius:6px;white-space:pre-wrap;overflow-wrap:anywhere}
        """;

    /// <summary>Pass results through <see cref="ResultPresentation.Prepare"/> first, so that secrets are masked.</summary>
    public static string Create(string name, string environment, DateTimeOffset started, IReadOnlyList<TestResult> results,
        IReadOnlyList<string> skipped, int notRun = 0)
    {
        static string E(string? text) => WebUtility.HtmlEncode(text ?? "");
        static string Time(double milliseconds) => milliseconds.ToString("N0", CultureInfo.InvariantCulture) + " ms";
        var passed = results.Count(result => result.Passed);
        var failed = results.Count - passed;
        var complete = failed == 0 && notRun == 0 && passed > 0;
        var html = new StringBuilder();
        html.Append($"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{E(name)}: {(complete ? "passed" : "failed")}</title>
            <style>{Style}</style>
            </head>
            <body><main>
            <h1>{E(name)}</h1>
            <div class="muted">Environment {E(environment)}, started {started.ToString("yyyy-MM-dd HH:mm:ss 'UTC'zzz", CultureInfo.InvariantCulture)}</div>
            <div class="totals">
            <div class="{(complete ? "pass" : "fail")}"><b>{(complete ? "Passed" : "Failed")}</b>result</div>
            <div><b>{passed}</b>passed</div><div><b>{failed}</b>failed</div><div><b>{skipped.Count}</b>skipped</div><div><b>{notRun}</b>not run</div>
            <div><b>{Time(results.Sum(result => result.DurationMs))}</b>response time</div>
            </div>

            """);
        // Failures come first and are open, because they are what a reader looks for.
        foreach (var result in results.OrderBy(result => result.Passed))
        {
            html.Append($"""
                <details{(result.Passed ? "" : " open")}><summary><span class="{(result.Passed ? "pass" : "fail")}">{(result.Passed ? "Passed" : "Failed")}</span>
                <span class="name">{E(result.Name)}</span><span class="muted">{result.StatusCode?.ToString(CultureInfo.InvariantCulture) ?? "no response"}, {Time(result.DurationMs)}</span></summary>
                <div class="content">
                <p><code>{E(result.Request)}</code></p>

                """);
            if (result.Attempts > 1) html.Append($"<p>Sent {result.Attempts} times. The earlier attempts failed.</p>\n");
            if (result.Error is not null) html.Append($"<p class=\"fail\">{E(result.Error)}</p>\n");
            if (result.Checks.Count > 0)
            {
                html.Append("<table><thead><tr><th>Check</th><th>Result</th><th>Detail</th></tr></thead><tbody>\n");
                foreach (var check in result.Checks.OrderBy(check => check.Passed))
                    html.Append($"<tr><td>{E(check.Name)}</td><td class=\"{(check.Passed ? "pass\">Passed" : "fail\">Failed")}</td><td>{E(check.Detail)}</td></tr>\n");
                html.Append("</tbody></table>\n");
            }
            if (result.Body.Length > 0)
            {
                var body = JsonPreview.Indent(result.Body);
                html.Append($"<div class=\"muted\">Response body</div><pre>{E(body.Length <= BodyLimit ? body : body[..BodyLimit])}</pre>\n");
                if (body.Length > BodyLimit) html.Append($"<p class=\"muted\">Only the first {BodyLimit} characters are shown.</p>\n");
            }
            html.Append("</div></details>\n");
        }
        if (skipped.Count > 0)
            html.Append($"<h2>Skipped</h2><ul>{string.Concat(skipped.Select(item => $"<li>{E(item)}</li>"))}</ul>\n");
        return html.Append("</main></body>\n</html>\n").ToString();
    }
}
