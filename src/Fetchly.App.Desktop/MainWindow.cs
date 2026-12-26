using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Fetchly.App.Core;

namespace Fetchly.App.Desktop;

public sealed partial class MainWindow : Window
{
    private readonly HttpClient importClient = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseDefaultCredentials = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
    })
    { Timeout = TimeSpan.FromSeconds(30) };
    private readonly List<TestRow> rows = [];
    private ApiProject project = new();
    private TestRow? activeRow;
    private ApiTest? active => activeRow?.Test;
    private ApiCheck? activeCheck;
    private ApiEnvironment? environment;
    private readonly Dictionary<string, string> captured = new(StringComparer.Ordinal);
    private string? projectPath;
    private CancellationTokenSource? runCancellation;
    private ITestRunner? runner;
    private bool loading;
    private bool busy;
    private bool closingConfirmed;
    private bool dirty
    {
        get;
        set { field = value; unsavedLabel.IsVisible = value; }
    }

    public void SetRunner(ITestRunner testRunner) => runner = testRunner;

    private Button Action(string text, Func<Task> action)
    {
        var button = new Button { Content = text };
        button.Click += async (_, _) => await GuardAsync(action);
        busyControls.Add(button);
        return button;
    }

    private async Task GuardAsync(Func<Task> action)
    {
        if (busy) return;
        busy = true;
        message.Classes.Set("error", false);
        foreach (var control in busyControls) control.IsEnabled = false;
        try { await action(); }
        catch (OperationCanceledException) { message.Text = "Cancelled. No further requests will be sent."; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or HttpRequestException or Win32Exception or
            JsonException or InvalidOperationException or ArgumentException or FormatException or NotSupportedException)
        {
            message.Text = $"Error: {Redact(ex.Message)}";
            message.Classes.Set("error", true);
        }
        finally
        {
            foreach (var control in busyControls) control.IsEnabled = true;
            runCollection.IsEnabled = rows.Count > 0;
            busy = false;
        }
    }

    private static Task OpenSupportPageAsync()
    {
        Process.Start(new ProcessStartInfo("https://github.com/sponsors/o0lp") { UseShellExecute = true });
        return Task.CompletedTask;
    }

    private void CaptureStrings()
    {
        if (loading) return;
        project.Name = projectName.Text ?? "";
        if (environment is null) project.BaseUrl = baseUrl.Text ?? "";
        else environment.BaseUrl = baseUrl.Text ?? "";
        workspaceLabel.Text = project.Name;
        serverLabel.Text = baseUrl.Text;
        if (active is null) return;
        active.Name = name.Text ?? "";
        active.Method = method.SelectedItem as string ?? "GET";
        active.Url = url.Text ?? "";
        active.Headers = headers.Text ?? "";
        active.Body = body.Text ?? "";
        active.Captures = captures.Text ?? "";
        active.Contains = contains.Text ?? "";
        active.JsonPath = jsonPath.Text ?? "";
        active.JsonValue = jsonValue.Text ?? "";
        if (int.TryParse(status.Text, out var code)) active.ExpectedStatus = code;
        if (int.TryParse(maxDuration.Text, out var milliseconds)) active.MaxDurationMs = milliseconds;
    }

    private void Capture()
    {
        CaptureStrings();
        if (active is not null)
        {
            if (!int.TryParse(status.Text, out var code) || code is < 100 or > 599)
                throw new InvalidDataException("Expected status must be between 100 and 599.");
            if (!int.TryParse(maxDuration.Text, out var duration) || duration is < 1 or > 300000)
                throw new InvalidDataException("Duration must be between 1 and 300000 ms.");
            active.ExpectedStatus = code;
            active.MaxDurationMs = duration;
        }

        var shared = RequestVariables.ParseLines(variables.Text ?? "");
        if (environment is null) project.Variables = shared;
        else environment.Variables = shared;
        project.Tests = rows.Select(row => row.Test).ToList();
    }

    private bool HasValidNumbers() =>
        int.TryParse(status.Text, out var code) && code is >= 100 and <= 599 &&
        int.TryParse(maxDuration.Text, out var duration) && duration is >= 1 and <= 300000;

    private void SelectTest()
    {
        if (loading) return;
        if (active is not null && !HasValidNumbers())
        {
            loading = true;
            testList.SelectedItem = activeRow;
            loading = false;
            message.Text = "Fix the expected status (100-599) and duration (1-300000 ms) before changing tests.";
            message.Classes.Set("error", true);
            return;
        }
        CaptureStrings();
        activeRow = testList.SelectedItem as TestRow;
        ShowTest();
    }

    private void TestEdited()
    {
        dirty = true;
        RefreshSummary();
        if (activeRow is not { Result: not null, Stale: false }) return;
        activeRow.Stale = true;
        results.Show(activeRow);
    }

    private void EnvironmentEdited()
    {
        foreach (var row in rows) row.Stale = row.Result is not null;
        results.Show(activeRow);
    }

    private void ShowTest()
    {
        loading = true;
        name.Text = active?.Name ?? "";
        method.SelectedItem = active?.Method ?? "GET";
        url.Text = active?.Url ?? "";
        headers.Text = active?.Headers ?? "";
        body.Text = active?.Body ?? "";
        captures.Text = active?.Captures ?? "";
        status.Text = (active?.ExpectedStatus ?? 200).ToString(CultureInfo.InvariantCulture);
        contains.Text = active?.Contains ?? "";
        jsonPath.Text = active?.JsonPath ?? "";
        jsonValue.Text = active?.JsonValue ?? "";
        maxDuration.Text = (active?.MaxDurationMs ?? 5000).ToString(CultureInfo.InvariantCulture);
        activeCheck = null;
        checks.Clear();
        if (active is not null)
            foreach (var check in active.Checks) checks.Add(check);
        loading = false;
        checkList.SelectedItem = checks.FirstOrDefault();
        ShowCheck();
        foreach (var control in testFields) control.IsEnabled = active is not null;
        RefreshSummary();
        results.Show(activeRow);
    }

    private void ShowCheck()
    {
        loading = true;
        checkName.Text = activeCheck?.Name ?? "";
        checkKind.SelectedItem = activeCheck?.Kind;
        checkPath.Text = activeCheck?.Path ?? "";
        checkExpected.Text = activeCheck?.Expected ?? "";
        foreach (var control in new Control[] { checkName, checkKind, checkPath, checkExpected })
            control.IsEnabled = activeCheck is not null;
        checkEditor.IsVisible = checks.Count > 0;
        noChecks.IsVisible = checks.Count == 0;
        loading = false;
    }

    private Task AddCheckAsync()
    {
        if (active is null) throw new InvalidOperationException("Select a test first.");
        var check = new ApiCheck();
        active.Checks.Add(check);
        checks.Add(check);
        checkList.SelectedItem = check;
        TestEdited();
        editorTabs.SelectedIndex = 2;
        Dispatcher.UIThread.Post(() => { checkName.Focus(); checkName.SelectAll(); }, DispatcherPriority.Background);
        return Task.CompletedTask;
    }

    private Task DuplicateCheckAsync()
    {
        if (active is null || activeCheck is null) throw new InvalidOperationException("Select a check first.");
        var check = new ApiCheck { Name = activeCheck.Name + " (copy)", Kind = activeCheck.Kind,
            Path = activeCheck.Path, Expected = activeCheck.Expected };
        var index = checks.IndexOf(activeCheck) + 1;
        active.Checks.Insert(index, check);
        checks.Insert(index, check);
        checkList.SelectedItem = check;
        TestEdited();
        return Task.CompletedTask;
    }

    private Task RemoveCheckAsync()
    {
        if (active is null || activeCheck is null) throw new InvalidOperationException("Select a check first.");
        var index = checks.IndexOf(activeCheck);
        active.Checks.RemoveAt(index);
        checks.RemoveAt(index);
        checkList.SelectedItem = checks.ElementAtOrDefault(Math.Min(index, checks.Count - 1));
        if (checks.Count == 0) { activeCheck = null; ShowCheck(); }
        TestEdited();
        return Task.CompletedTask;
    }

    private Task MoveCheckAsync(int direction)
    {
        if (active is null || activeCheck is null) throw new InvalidOperationException("Select a check first.");
        var index = checks.IndexOf(activeCheck);
        var target = index + direction;
        if (target < 0 || target >= checks.Count) return Task.CompletedTask;
        var selected = activeCheck;
        active.Checks.RemoveAt(index);
        active.Checks.Insert(target, selected);
        checks.Move(index, target);
        checkList.SelectedItem = selected;
        TestEdited();
        return Task.CompletedTask;
    }

    private void LoadProject(ApiProject value)
    {
        loading = true;
        project = value;
        activeRow = null;
        rows.Clear();
        rows.AddRange(project.Tests.Select(test => new TestRow(test)));
        testSearch.Text = "";
        search.Text = "";
        projectName.Text = project.Name;
        ShowEnvironment(null);
        privateVariables.Text = "";
        workspaceLabel.Text = project.Name;
        FilterOperations();
        FilterTests();
        sidebarTabs.SelectedIndex = rows.Count == 0 && project.Operations.Count > 0 ? 1 : 0;
        loading = false;
        testList.SelectedItem = rows.FirstOrDefault();
        ShowTest();
        dirty = false;
        Title = $"Fetchly / {project.Name}";
    }

    private void FilterOperations()
    {
        operations.Clear();
        var filter = search.Text ?? "";
        foreach (var op in project.Operations.Where(op => op.ToString().Contains(filter, StringComparison.OrdinalIgnoreCase)))
            operations.Add(op);
        operationCount.Text = $"{project.Operations.Count}";
    }

    private void FilterTests()
    {
        var wasLoading = loading;
        loading = true;
        var filter = testSearch.Text ?? "";
        visibleRows.Clear();
        foreach (var row in rows.Where(row => $"{row.Method} {row.Test.Name}".Contains(filter, StringComparison.OrdinalIgnoreCase)))
            visibleRows.Add(row);
        testList.SelectedItem = activeRow is not null && visibleRows.Contains(activeRow) ? activeRow : null;
        testCount.Text = $"{rows.Count}";
        if (!busy) runCollection.IsEnabled = rows.Count > 0;
        loading = wasLoading;
    }

    private async Task<bool> ConfirmDiscardAsync()
    {
        if (!dirty) return true;
        var decision = false;
        var dialog = new Window
        {
            Title = "Unsaved workspace",
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var discard = new Button { Content = "Discard changes", Classes = { "outline" } };
        var keep = new Button { Content = "Keep editing", IsDefault = true, IsCancel = true, Classes = { "primary" } };
        discard.Click += (_, _) => { decision = true; dialog.Close(); };
        keep.Click += (_, _) => dialog.Close();
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16,
            Children = { Note("This workspace has unsaved changes."), Row(keep, discard) }
        };
        await dialog.ShowDialog(this);
        return decision;
    }

    private async Task NewWorkspaceAsync()
    {
        if (!await ConfirmDiscardAsync()) return;
        projectPath = null;
        LoadProject(new ApiProject());
        message.Text = "New workspace.";
    }

    private static readonly FilePickerFileType ProjectType = new("Fetchly project") { Patterns = new[] { "*.fetchly.json" } };
    private async Task OpenProjectAsync()
    {
        if (!await ConfirmDiscardAsync()) return;
        var selected = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open Fetchly project",
            AllowMultiple = false,
            FileTypeFilter = new[] { ProjectType }
        });
        if (selected.Count == 0) return;
        var path = selected[0].TryGetLocalPath() ?? throw new IOException("Only local project files are supported.");
        var loaded = await ProjectStore.LoadAsync(path);
        LoadProject(loaded);
        projectPath = path;
        message.Text = $"Opened {Path.GetFileName(path)}.";
    }

    private Task SaveProjectAsync() => SaveProjectAsync(false);
    private async Task SaveProjectAsync(bool saveAs)
    {
        Capture();
        var path = saveAs ? null : projectPath;
        if (path is null)
        {
            var selected = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save Fetchly project",
                SuggestedFileName = "workspace.fetchly.json",
                FileTypeChoices = new[] { ProjectType },
                DefaultExtension = "fetchly.json",
                ShowOverwritePrompt = true
            });
            if (selected is null) return;
            path = selected.TryGetLocalPath() ?? throw new IOException("Only local project files are supported.");
        }
        await ProjectStore.SaveAsync(project, path);
        projectPath = path;
        dirty = false;
        Title = $"Fetchly / {project.Name}";
        message.Text = $"Saved {Path.GetFileName(path)}. Private overrides were not saved.";
    }

    private async Task ImportUrlAsync()
    {
        if (!await ConfirmDiscardAsync()) return;
        message.Text = "Importing definition...";
        var imported = await new OpenApiImporter(importClient).ImportUrlAsync(source.Text ?? "");
        projectPath = null;
        LoadProject(imported);
        dirty = true;
        message.Text = $"Imported {project.Operations.Count} operations. Select one to create a test.";
    }

    private async Task ImportFileAsync()
    {
        if (!await ConfirmDiscardAsync()) return;
        var selected = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import OpenAPI JSON or YAML",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("OpenAPI") { Patterns = new[] { "*.json", "*.yaml", "*.yml" } } }
        });
        if (selected.Count == 0) return;
        var path = selected[0].TryGetLocalPath() ?? throw new IOException("Only local definition files are supported.");
        var imported = await new OpenApiImporter(importClient).ImportFileAsync(path);
        projectPath = null;
        LoadProject(imported);
        dirty = true;
        message.Text = $"Imported {project.Operations.Count} operations. Review server, path parameters and authentication before running.";
    }

    private Task CreateFromOperationAsync()
    {
        Capture();
        if (operationList.SelectedItem is not ApiOperation op)
            throw new InvalidOperationException("Select an API operation first.");
        AddTest(new ApiTest
        {
            Name = $"{op.Method} {op.Path}",
            Method = op.Method,
            Url = "{{baseUrl}}" + Regex.Replace(op.Path, @"\{([^{}]+)\}", "{{$1}}"),
            Body = JsonPreview.Indent(op.Body),
            Headers = op.Body.Length > 0 ? "Content-Type: application/json" : "",
            ExpectedStatus = op.ExpectedStatus
        });
        return Task.CompletedTask;
    }

    private Task NewTestAsync()
    {
        Capture();
        AddTest(new ApiTest());
        return Task.CompletedTask;
    }

    private Task ImportCurlAsync()
    {
        Capture();
        var test = CurlCommand.Parse(curl.Text ?? "", out var notes);
        importFlyout.Hide();
        curl.Text = "";
        AddTest(test);
        if (notes.Count > 0) message.Text = "Test added. " + string.Join(' ', notes);
        return Task.CompletedTask;
    }

    private async Task CopyCurlAsync()
    {
        Capture();
        if (active is null) throw new InvalidOperationException("Select a test first.");
        if (Clipboard is not { } clipboard) throw new InvalidOperationException("The clipboard is not available.");
        await clipboard.SetTextAsync(CurlCommand.Format(active, project.GetVariables(environment)));
        message.Text = "Copied as cURL. Private, captured and generated values are left as {{name}}.";
    }

    private Task DuplicateAsync()
    {
        Capture();
        if (active is null) throw new InvalidOperationException("Select a test first.");
        var copy = JsonSerializer.Deserialize<ApiTest>(JsonSerializer.Serialize(active))
            ?? throw new InvalidDataException("The selected test could not be duplicated.");
        copy.Name += " (copy)";
        AddTest(copy);
        return Task.CompletedTask;
    }

    private Task DeleteAsync()
    {
        if (activeRow is null) throw new InvalidOperationException("Select a test first.");
        var index = rows.IndexOf(activeRow);
        rows.RemoveAt(index);
        activeRow = null;
        FilterTests();
        var next = rows.ElementAtOrDefault(Math.Min(index, rows.Count - 1));
        testList.SelectedItem = next is not null && visibleRows.Contains(next) ? next : visibleRows.FirstOrDefault();
        if (activeRow is null) ShowTest();
        dirty = true;
        return Task.CompletedTask;
    }

    private void AddTest(ApiTest test)
    {
        var row = new TestRow(test);
        rows.Add(row);
        testSearch.Text = "";
        FilterTests();
        sidebarTabs.SelectedIndex = 0;
        testList.SelectedItem = row;
        testList.ScrollIntoView(row);
        message.Text = "Test added. Press Ctrl+Enter to run it.";
        dirty = true;
    }

    private Dictionary<string, string> GetVariables()
    {
        var values = project.GetVariables(environment);
        var server = values["baseUrl"];
        foreach (var pair in RequestVariables.FromProcess()) values[pair.Key] = pair.Value;
        foreach (var pair in RequestVariables.ParseLines(privateVariables.Text ?? "")) values[pair.Key] = pair.Value;
        foreach (var pair in captured) values[pair.Key] = pair.Value;
        values["baseUrl"] = server;
        return values;
    }

    private IEnumerable<string> PrivateValues()
    {
        foreach (var line in (privateVariables.Text ?? "").Split('\n'))
        {
            var separator = line.IndexOf('=');
            if (separator > 0 && line[(separator + 1)..].Trim() is { Length: > 0 } secret)
                yield return secret;
        }
        foreach (var secret in RequestVariables.FromProcess().Values.Where(value => value.Length > 0)) yield return secret;
    }

    private string Redact(string value) => ResultPresentation.Redact(value, PrivateValues());

    private async Task RunAsync(bool collection)
    {
        Capture();
        if (runner is null) throw new InvalidOperationException("Fetchly execution dependency has not been configured.");
        var selected = collection ? rows.ToArray() : activeRow is null ? [] : new[] { activeRow };
        if (selected.Length == 0) throw new InvalidOperationException("Create or select a test first.");
        if (collection) captured.Clear();
        var values = GetVariables();
        CollectionRun.Preflight(selected.Select(row => row.Test), values);
        using var cancellation = new CancellationTokenSource();
        runCancellation = cancellation;
        cancel.IsVisible = true;
        runCollection.IsVisible = false;
        // Tests stay selectable so finished results can be read while the rest of a collection runs.
        editor.IsEnabled = false;
        foreach (var row in selected) row.Reset();
        var passed = 0;
        try
        {
            foreach (var row in selected)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                message.Text = Redact($"Running {row.Test.Name}...");
                row.Start();
                results.Show(activeRow);
                var result = await CollectionRun.RunAsync(runner, row.Test, values, cancellation.Token);
                foreach (var capture in Core.Capture.Parse(row.Test.Captures))
                    if (values.TryGetValue(capture.Name, out var value)) captured[capture.Name] = value;
                    else captured.Remove(capture.Name);
                if (result.Passed) passed++;
                row.Complete(ResultPresentation.Prepare(result, PrivateValues()));
                BoundStoredBodies(row);
                if (row == activeRow) results.Show(row);
            }
            message.Text = $"{passed}/{selected.Length} passed. {selected.Length - passed} failed.";
        }
        finally
        {
            foreach (var row in selected)
                if (row.State == RunState.Running) row.Reset();
            runCancellation = null;
            cancel.IsVisible = false;
            runCollection.IsVisible = true;
            editor.IsEnabled = true;
            results.Show(activeRow);
        }
    }

    private void BoundStoredBodies(TestRow latest)
    {
        var total = latest.Result?.Body.Length ?? 0;
        foreach (var row in Enumerable.Reverse(rows).Where(row => row != latest && row.Result is not null))
        {
            total += row.Result!.Body.Length;
            if (total > ResultPresentation.ReportLimit)
                row.DropBody("[Response body released to keep the desktop responsive. Run this test again to see it.]");
        }
    }
}
