using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Fetchly.App.Core;
using Fetchly.App.Desktop;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Softly.Automation.MSTest;
using TestResult = Fetchly.App.Core.TestResult;

[assembly: DoNotParallelize]

namespace Fetchly.App.Desktop.Tests;

/// <summary>Runs the real window without a display. Controls are found by the names that screen readers use.</summary>
public abstract class DesktopTest : SoftlyTest
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(DesktopTest));

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<DesktopApp>()
        .UseSkia().WithInterFont().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    protected static Task OnWindowAsync(Func<MainWindow, Task> test, ITestRunner? runner = null) => Session.Dispatch(async () =>
    {
        var window = new MainWindow();
        window.SetRunner(runner ?? new RecordingRunner());
        window.Show();
        await test(window);
        return true;
    }, CancellationToken.None);

    protected static T Find<T>(Window window, string name) where T : Control =>
        window.GetLogicalDescendants().OfType<T>().FirstOrDefault(control =>
            AutomationProperties.GetName(control) == name || control is ContentControl { Content: string text } && text == name)
        ?? throw new InvalidOperationException($"No {typeof(T).Name} is named '{name}'.");

    protected static void Click(Window window, string name) =>
        Find<Button>(window, name).RaiseEvent(new(Button.ClickEvent));

    protected static void OpenTab(Window window, string name)
    {
        foreach (var tabs in window.GetLogicalDescendants().OfType<TabControl>())
            foreach (var tab in tabs.Items.OfType<TabItem>())
                if (tab.Header as string == name || (tab.Header as Control)?.GetLogicalDescendants().OfType<TextBlock>().FirstOrDefault()?.Text == name)
                    tabs.SelectedItem = tab;
        Dispatcher.UIThread.RunJobs();
    }

    protected static string VisibleText(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        return string.Join('\n', window.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible).Select(block => block.Text));
    }

    protected static async Task WaitForAsync(Window window, string text)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            if (VisibleText(window).Contains(text, StringComparison.Ordinal)) return;
            await Task.Delay(10);
        }
        throw new InvalidOperationException($"'{text}' did not appear. The window shows:\n{VisibleText(window)}");
    }

    /// <summary>Set FETCHLY_SCREENSHOTS to a folder to keep a picture of the window.</summary>
    protected static void Capture(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("FETCHLY_SCREENSHOTS") is not { Length: > 0 } folder) return;
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(folder, name + ".png"), new PngBitmapEncoderOptions());
    }

    protected sealed class RecordingRunner(Func<ApiTest, IReadOnlyDictionary<string, string>, bool>? passes = null) : ITestRunner
    {
        public List<ApiTest> Sent { get; } = [];

        public Task<TestResult> RunAsync(ApiTest test, IReadOnlyDictionary<string, string> variables, CancellationToken token = default)
        {
            Sent.Add(test);
            var passed = passes?.Invoke(test, variables) ?? true;
            return Task.FromResult(new TestResult(test.Name, passed ? 200 : 500, 12, """{"id":1,"name":"Milo"}""",
                [new("HTTP status", passed, passed ? "Expected 200; received 200." : "Expected 200; received 500.", "200", passed ? "200" : "500")])
            { Request = $"{test.Method} {test.Url}", Size = 22 });
        }
    }
}
