using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Fetchly.App.Core;

namespace Fetchly.App.Desktop;

/// <summary>Shows the latest result of the selected test: outcome, checks (failures first) and response body.</summary>
internal sealed class ResultsView : Border
{
    // Larger bodies are shown without colouring to keep text layout responsive.
    private const int HighlightLimit = 4000;
    private readonly StackPanel content = new();

    public ResultsView()
    {
        Classes.Add("results");
        Child = new ScrollViewer { Content = content };
    }

    public void Show(TestRow? row)
    {
        content.Children.Clear();
        if (row is null)
            Empty("No test selected", "Import an API or create a test to get started.");
        else if (row.State == RunState.Running)
            Empty("Running...", "Waiting for the response.");
        else if (row.Result is not { } result)
            Empty("Not run yet", "Run this test to see its checks and response here.");
        else
        {
            if (row.Results.Count > 1) content.Children.Add(RowPicker(row));
            ShowResult(result, row.Stale);
        }
    }

    private StackPanel RowPicker(TestRow row)
    {
        var picker = new ComboBox
        {
            ItemsSource = row.Results.Select(result => $"{(result.Passed ? "Passed" : "Failed")}: {result.Name}").ToArray(),
            SelectedIndex = row.Results.ToList().IndexOf(row.Result!),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedIndex < 0) return;
            row.Select(picker.SelectedIndex);
            Show(row);
        };
        var panel = MainWindow.Label($"{row.Results.Count(result => result.Passed)} of {row.Results.Count} data rows passed", picker);
        panel.Margin = new Thickness(20, 16, 20, 0);
        return panel;
    }

    private void Empty(string title, string detail) => content.Children.Add(new StackPanel
    {
        Margin = new Thickness(20, 18),
        Spacing = 6,
        Children = { Text(title, "big"), Text(detail, "muted") }
    });

    private void ShowResult(TestResult result, bool stale)
    {
        var summary = new WrapPanel { Margin = new Thickness(20, 18, 20, 14) };
        var passed = result.Checks.Count(check => check.Passed);
        summary.Children.Add(Stat(result.Passed ? "Passed" : "Failed",
            result.Error is null ? $"{passed} of {result.Checks.Count} checks passed" : "No response", result.Passed ? "pass" : "fail"));
        if (result.StatusCode is { } code)
        {
            summary.Children.Add(Stat($"{code}", "Status"));
            summary.Children.Add(Stat($"{result.DurationMs:F0} ms", "Duration"));
            summary.Children.Add(Stat(result.Size < 1024 ? $"{result.Size} B" : $"{result.Size / 1024.0:F1} KB", "Size"));
        }
        if (result.Attempts > 1) summary.Children.Add(Stat($"{result.Attempts}", "Attempts"));
        content.Children.Add(summary);
        if (stale)
        {
            var note = Text("Edited since this run. Run again to refresh the result.", "muted");
            note.Margin = new Thickness(20, 0, 20, 14);
            content.Children.Add(note);
        }
        if (result.Request.Length > 0)
        {
            var request = Text(result.Request, "mono", "muted");
            request.Margin = new Thickness(20, 0, 20, 14);
            content.Children.Add(request);
        }
        content.Children.Add(Rule());

        if (result.Error is not null)
            content.Children.Add(Failure("Request failed", Text(result.Error, "mono")));
        foreach (var check in result.Checks.Where(check => !check.Passed))
            content.Children.Add(Failure(check.Name, FailureDetail(check)));
        foreach (var check in result.Checks.Where(check => check.Passed))
            content.Children.Add(PassedCheck(check));
        if (result.Error is not null) return;

        content.Children.Add(Rule());
        ShowHeaders(result);
        ShowBody(result);
    }

    private void ShowHeaders(TestResult result)
    {
        var list = new StackPanel { Spacing = 6 };
        foreach (var header in result.Headers)
        {
            var value = new SelectableTextBlock { Text = header.Value, TextWrapping = TextWrapping.Wrap, Classes = { "mono" } };
            list.Children.Add(new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("2*,3*"),
                ColumnSpacing = 10,
                Children = { Text(header.Key, "muted"), MainWindow.At(value, 1) }
            });
        }
        content.Children.Add(new Expander
        {
            Header = $"Response headers ({result.Headers.Count})",
            Content = list,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(20, 12, 20, 4)
        });
    }

    private void ShowBody(TestResult result)
    {
        var title = Text("Response body", "strong");
        title.VerticalAlignment = VerticalAlignment.Center;
        content.Children.Add(new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"),
            Margin = new Thickness(20, 8, 9, 4),
            Children =
            {
                title,
                MainWindow.At(CopyButton("Copy body", () => result.Body), 1),
                MainWindow.At(CopyButton("Copy report", () => Report(result)), 2)
            }
        });
        if (result.Body.Length == 0)
        {
            var empty = Text("The response had no body.", "muted");
            empty.Margin = new Thickness(20, 0, 20, 20);
            content.Children.Add(empty);
            return;
        }

        var body = new SelectableTextBlock
        {
            Margin = new Thickness(20, 0, 20, 20),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 21,
            Classes = { "mono" }
        };
        body[!SelectableTextBlock.SelectionBrushProperty] = new DynamicResourceExtension("AppAccent");
        body[!SelectableTextBlock.SelectionForegroundBrushProperty] = new DynamicResourceExtension("AppOnAccent");
        var lines = JsonPreview.Format(result.Body);
        if (lines is null)
            body.Text = result.Body;
        else if (lines.Sum(line => line.Tokens.Count) > HighlightLimit)
            body.Text = string.Join('\n', lines.Select(line => string.Concat(line.Tokens.Select(token => token.Text))));
        else
            AddHighlighted(body.Inlines!, lines, result.Checks
                .Where(check => !check.Passed && check.Path is not null).Select(check => check.Path!).ToHashSet());
        content.Children.Add(body);
    }

    private static void AddHighlighted(InlineCollection inlines, IReadOnlyList<JsonLine> lines, HashSet<string> failedPaths)
    {
        for (var index = 0; index < lines.Count; index++)
        {
            var failed = failedPaths.Contains(lines[index].Path);
            foreach (var token in lines[index].Tokens)
            {
                var run = new Run(token.Text);
                var brush = token.Kind switch
                {
                    JsonTokenKind.Key => "AppJsonKey",
                    JsonTokenKind.String => failed ? "AppFail" : "AppJsonString",
                    JsonTokenKind.Literal => failed ? "AppFail" : "AppJsonLiteral",
                    _ => null
                };
                if (brush is not null) run[!TextElement.ForegroundProperty] = new DynamicResourceExtension(brush);
                if (failed && !string.IsNullOrWhiteSpace(token.Text))
                    run[!TextElement.BackgroundProperty] = new DynamicResourceExtension("AppFailBackground");
                inlines.Add(run);
            }
            if (index < lines.Count - 1) inlines.Add(new Run("\n"));
        }
    }

    private Button CopyButton(string label, Func<string> text)
    {
        var button = new Button { Content = label };
        button.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
            await clipboard.SetTextAsync(text());
            button.Content = "Copied";
            await Task.Delay(1500);
            button.Content = label;
        };
        return button;
    }

    private static string Report(TestResult result)
    {
        var report = new StringBuilder();
        ResultPresentation.Append(report, result, []);
        return report.ToString();
    }

    private static Border Failure(string name, Control detail) => new()
    {
        Classes = { "failure" },
        Padding = new Thickness(20, 11),
        Child = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("25,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            RowSpacing = 5,
            Children =
            {
                Text("\u2715", "fail", "strong"),
                MainWindow.At(Text(name, "strong"), 1),
                MainWindow.At(detail, 1, 1)
            }
        }
    };

    private static Control FailureDetail(CheckResult check)
    {
        if (check.Expected is null || check.Received is null) return Text(check.Detail, "mono");
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("72,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto"),
            RowSpacing = 3,
            Children =
            {
                Text("Expected", "muted"), MainWindow.At(Text(check.Expected, "mono"), 1),
                MainWindow.At(Text("Received", "muted"), 0, 1), MainWindow.At(Text(check.Received, "mono", "fail"), 1, 1)
            }
        };
        if (check.Path is not null)
        {
            grid.Children.Add(MainWindow.At(Text("At", "muted"), 0, 2));
            grid.Children.Add(MainWindow.At(Text(check.Path, "mono"), 1, 2));
        }
        return grid;
    }

    private static Grid PassedCheck(CheckResult check)
    {
        var value = Text(check.Received ?? "", "mono", "muted");
        value.TextWrapping = TextWrapping.NoWrap;
        value.TextTrimming = TextTrimming.CharacterEllipsis;
        value.TextAlignment = TextAlignment.Right;
        ToolTip.SetTip(value, check.Detail);
        return new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("25,3*,2*"),
            Margin = new Thickness(20, 9),
            Children = { Text("\u2713", "pass", "strong"), MainWindow.At(Text(check.Name), 1), MainWindow.At(value, 2) }
        };
    }

    private static StackPanel Stat(string value, string label, params string[] classes) => new()
    {
        Margin = new Thickness(0, 0, 26, 4),
        Children = { Text(value, ["big", .. classes]), Text(label, "muted") }
    };

    private static Border Rule() => new() { Classes = { "rule" } };

    private static TextBlock Text(string text, params string[] classes)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        block.Classes.AddRange(classes);
        return block;
    }
}
