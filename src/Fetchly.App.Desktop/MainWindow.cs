using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Fetchly.App.Core;

namespace Fetchly.App.Desktop;

public sealed class MainWindow : Window
{
    private readonly HttpClient importClient = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseDefaultCredentials = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
    })
    { Timeout = TimeSpan.FromSeconds(30) };
    private readonly ObservableCollection<ApiOperation> operations = [];
    private readonly ObservableCollection<ApiTest> tests = [];
    private readonly ObservableCollection<ApiCheck> checks = [];
    private ApiProject project = new();
    private ApiTest? active;
    private ApiCheck? activeCheck;
    private string? projectPath;
    private CancellationTokenSource? runCancellation;
    private ITestRunner? runner;
    private bool loading;
    private bool dirty;
    private bool closingConfirmed;
    private readonly List<Control> busyControls = [];
    private readonly TextBox source = Input("https://example.com/openapi.json");
    private readonly TextBox search = Input("Filter operations...");
    private readonly TextBox projectName = Input("Project name");
    private readonly TextBox baseUrl = Input("https://api.example.com");
    private readonly TextBox name = Input("Test name");
    private readonly ComboBox method = new() { ItemsSource = new[] { "GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS", "TRACE" }, SelectedIndex = 0, MinWidth = 115 };
    private readonly TextBox url = Input("{{baseUrl}}/resource?query=value");
    private readonly TextBox headers = Input("Content-Type: application/json", true);
    private readonly TextBox body = Input("Request body", true);
    private readonly TextBox status = Input("200");
    private readonly TextBox contains = Input("Optional response text");
    private readonly TextBox jsonPath = Input("Optional JSON path, e.g. $.data.id");
    private readonly TextBox jsonValue = Input("Expected JSON value, e.g. 42 or \"ready\"");
    private readonly TextBox maxDuration = Input("5000");
    private readonly TextBox variables = Input("tenant=demo\nresourceId=123", true);
    private readonly TextBox privateVariables = Input("token=... (memory only)", true);
    private readonly ListBox checkList = new() { MinHeight = 100, MaxHeight = 180 };
    private readonly TextBox checkName = Input("Check name");
    private readonly ComboBox checkKind = new() { ItemsSource = ApiCheck.Kinds, SelectedIndex = 3 };
    private readonly TextBox checkPath = Input("$.data.id");
    private readonly TextBox checkExpected = Input("Expected value");
    private readonly TextBox output = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontFamily = FontFamily.Parse("monospace"), MinHeight = 180 };
    private readonly TextBlock message = new() { Text = "Ready. Import an OpenAPI definition or create a test.", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock operationDetail = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.7 };
    private readonly ListBox operationList = new() { MinHeight = 120 };
    private readonly ListBox testList = new() { MinHeight = 100 };
    private readonly Button cancel = new() { Content = "Cancel run", IsEnabled = false };
    private readonly Grid editor;

    public MainWindow()
    {
        Title = "Fetchly / API test studio";
        Width = 1280;
        Height = 880;
        MinWidth = 800;
        MinHeight = 600;
        Background = new SolidColorBrush(Color.Parse("#101722"));
        operationList.ItemsSource = operations;
        testList.ItemsSource = tests;
        checkList.ItemsSource = checks;
        checkList.ItemTemplate = new FuncDataTemplate<ApiCheck>((_, _) => new TextBlock
        {
            [!TextBlock.TextProperty] = new Binding(nameof(ApiCheck.Name))
        });
        testList.ItemTemplate = new FuncDataTemplate<ApiTest>((_, _) => new TextBlock
        {
            [!TextBlock.TextProperty] = new Binding(nameof(ApiTest.Name))
        });
        var top = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = "FETCHLY   /   API TEST STUDIO", FontSize = 23, FontWeight = FontWeight.Bold },
                Row(Action("New workspace", NewWorkspaceAsync), Action("Open project", OpenProjectAsync),
                    Action("Save project", SaveProjectAsync), Action("Save as", () => SaveProjectAsync(true))),
                new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"),
                    ColumnSpacing = 8,
                    Children = { At(source, 0), At(Action("Import URL", ImportUrlAsync), 1), At(Action("Import file", ImportFileAsync), 2) }
                }
            }
        };
        var left = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto,*,Auto"), RowSpacing = 8 };
        left.Children.Add(At(new TextBlock { Text = "API OPERATIONS", FontWeight = FontWeight.Bold }, row: 0));
        left.Children.Add(At(search, row: 1));
        left.Children.Add(At(operationList, row: 2));
        left.Children.Add(At(Action("Create test from operation", CreateFromOperationAsync), row: 3));
        left.Children.Add(At(new TextBlock { Text = "SAVED TEST CASES", FontWeight = FontWeight.Bold, Margin = new Thickness(0, 12, 0, 0) }, row: 4));
        left.Children.Add(At(testList, row: 5));
        left.Children.Add(At(Row(Action("+ Test", NewTestAsync), Action("Duplicate", DuplicateAsync), Action("Delete", DeleteAsync)), row: 6));

        var requestTab = new ScrollViewer
        {
            Content = Stack(Label("Test name", name), Label("Method and URL (query parameters go in the URL)", new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                ColumnSpacing = 8,
                Children = { At(method), At(url, 1) }
            }),
                operationDetail, Label("Headers - one Name: value per line", headers), Label("Body", body))
        };
        var assertionTab = new ScrollViewer
        {
            Content = Stack(Note("Every test always checks status and duration. Add named checks for additional expectations."),
                Label("Expected HTTP status", status), Label("Maximum duration (milliseconds)", maxDuration),
                Label("Response must contain (optional, case-sensitive)", contains),
                Label("JSON path (optional: $.property.child or $.items[0].id)", jsonPath),
                Label("Expected value (JSON literal)", jsonValue),
                Label("Additional named checks", checkList),
                Row(Action("+ Check", AddCheckAsync), Action("Duplicate", DuplicateCheckAsync),
                    Action("Remove", RemoveCheckAsync), Action("Move up", () => MoveCheckAsync(-1)),
                    Action("Move down", () => MoveCheckAsync(1))),
                Label("Check name", checkName), Label("Check type", checkKind),
                Label("JSON path (for JSON checks)", checkPath),
                Label("Expected value (JSON literal, type, status, milliseconds or text)", checkExpected),
                Note("JSON types: object, array, string, number, boolean, null. Exists and missing do not use an expected value."),
                Note("All configured assertions must pass. Tests run sequentially; no scripts are executed."))
        };
        privateVariables.PasswordChar = '*';
        var showPrivate = new CheckBox { Content = "Show private overrides" };
        showPrivate.IsCheckedChanged += (_, _) => privateVariables.PasswordChar = showPrivate.IsChecked == true ? '\0' : '*';
        var environmentTab = new ScrollViewer
        {
            Content = Stack(Label("Workspace name", projectName), Label("Base URL", baseUrl),
                Label("Shared variables - name=value, saved with the project", variables),
                Label("Private overrides - name=value, memory only", privateVariables),
                showPrivate,
                Note("Use {{name}} in URLs, headers and bodies. {{baseUrl}} is provided automatically. Private overrides take precedence. Environment variables named FETCHLY_VAR_name also override shared variables."),
                Note("Never save real credentials in the request or shared variables. Use Authorization: Bearer {{token}} with a private override. Projects contain plain text, not an encrypted vault."))
        };
        editor = new Grid { RowDefinitions = new RowDefinitions("*,Auto,*"), RowSpacing = 12 };
        editor.Children.Add(At(new TabControl
        {
            Items =
        {
            new TabItem { Header = "Request", Content = requestTab },
            new TabItem { Header = "Assertions", Content = assertionTab },
            new TabItem { Header = "Environment", Content = environmentTab }
        }
        }, row: 0));
        editor.Children.Add(At(Row(Action("Run selected", () => RunAsync(false)), Action("Run collection", () => RunAsync(true)), cancel), row: 1));
        editor.Children.Add(At(output, row: 2));
        var middle = new Grid { ColumnDefinitions = new ColumnDefinitions("340,Auto,*"), ColumnSpacing = 16 };
        middle.Children.Add(At(left, 0));
        middle.Children.Add(At(new GridSplitter { Width = 4, Background = Brushes.DimGray, ResizeDirection = GridResizeDirection.Columns }, 1));
        middle.Children.Add(At(editor, 2));
        Content = new Grid
        {
            Margin = new Thickness(24),
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            RowSpacing = 18,
            Children = { At(top, row: 0), At(middle, row: 1), At(message, row: 2) }
        };
        url.MinWidth = 80;
        headers.Height = 115;
        body.Height = 170;
        variables.Height = 140;
        privateVariables.Height = 110;
        operationList.SelectionChanged += (_, _) =>
        {
            if (operationList.SelectedItem is ApiOperation op)
                operationDetail.Text = $"{op.Tag}: {op.Summary}\n{string.Join(", ", op.Parameters)}";
        };
        testList.SelectionChanged += (_, _) =>
        {
            if (loading) return;
            if (active is not null && !HasValidNumbers())
            {
                loading = true;
                testList.SelectedItem = active;
                loading = false;
                message.Text = "Fix the expected status (100-599) and duration (1-300000 ms) before changing tests.";
                return;
            }
            CaptureStrings();
            active = testList.SelectedItem as ApiTest;
            ShowTest();
        };
        checkList.SelectionChanged += (_, _) =>
        {
            if (loading) return;
            activeCheck = checkList.SelectedItem as ApiCheck;
            ShowCheck();
        };
        foreach (var field in new[] { checkName, checkPath, checkExpected })
            field.PropertyChanged += (_, args) =>
            {
                if (!loading && activeCheck is not null && args.Property == TextBox.TextProperty)
                {
                    activeCheck.Name = checkName.Text ?? "";
                    activeCheck.Path = checkPath.Text ?? "";
                    activeCheck.Expected = checkExpected.Text ?? "";
                    dirty = true;
                }
            };
        checkKind.SelectionChanged += (_, _) =>
        {
            if (!loading && activeCheck is not null && checkKind.SelectedItem is string kind)
            {
                activeCheck.Kind = kind;
                dirty = true;
            }
        };
        search.TextChanged += (_, _) => FilterOperations();
        foreach (var field in new[] { name, url, headers, body, status, contains, jsonPath, jsonValue, maxDuration, variables, projectName, baseUrl })
            field.PropertyChanged += (_, args) =>
            {
                if (!loading && args.Property == TextBox.TextProperty)
                {
                    dirty = true;
                    CaptureStrings();
                }
            };
        method.SelectionChanged += (_, _) => { if (!loading) { dirty = true; CaptureStrings(); } };
        cancel.Click += (_, _) => runCancellation?.Cancel();
        Closing += async (_, args) =>
        {
            if (closingConfirmed) return;
            args.Cancel = true;
            if (runCancellation is not null)
            {
                message.Text = "Cancel the active run before closing.";
                return;
            }
            if (await ConfirmDiscardAsync())
            {
                closingConfirmed = true;
                Dispatcher.UIThread.Post(Close);
            }
        };
        Closed += (_, _) => { runCancellation?.Cancel(); importClient.Dispose(); (runner as IDisposable)?.Dispose(); };
        LoadProject(new ApiProject());
    }

    public void SetRunner(ITestRunner testRunner) => runner = testRunner;

    private static TextBox Input(string watermark, bool multiline = false) => new()
    {
        Watermark = watermark,
        AcceptsReturn = multiline,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        MinWidth = 80
    };

    private static TextBlock Note(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.7 };
    private static StackPanel Stack(params Control[] children)
    {
        var panel = new StackPanel { Spacing = 12, Margin = new Thickness(0, 12, 8, 12) };
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }
    private static StackPanel Label(string text, Control child)
    {
        AutomationProperties.SetName(child, text);
        return new() { Spacing = 5, Children = { new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, child } };
    }
    private static WrapPanel Row(params Control[] children)
    {
        var panel = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var child in children) child.Margin = new Thickness(0, 0, 8, 8);
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }
    private static T At<T>(T control, int column = 0, int row = 0) where T : Control
    {
        Grid.SetColumn(control, column);
        Grid.SetRow(control, row);
        return control;
    }

    private Button Action(string text, Func<Task> action)
    {
        var button = new Button { Content = text };
        button.Click += async (_, _) => await GuardAsync(action);
        busyControls.Add(button);
        return button;
    }

    private async Task GuardAsync(Func<Task> action)
    {
        foreach (var control in busyControls) control.IsEnabled = false;
        try { await action(); }
        catch (OperationCanceledException) { message.Text = "Cancelled. No further requests will be sent."; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or HttpRequestException or
            JsonException or InvalidOperationException or ArgumentException or FormatException or NotSupportedException)
        {
            message.Text = $"Error: {Redact(ex.Message)}";
        }
        finally
        {
            foreach (var control in busyControls) control.IsEnabled = true;
        }
    }

    private void CaptureStrings()
    {
        if (loading) return;
        project.Name = projectName.Text ?? "";
        project.BaseUrl = baseUrl.Text ?? "";
        if (active is null) return;
        active.Name = name.Text ?? "";
        active.Method = method.SelectedItem as string ?? "GET";
        active.Url = url.Text ?? "";
        active.Headers = headers.Text ?? "";
        active.Body = body.Text ?? "";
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

        project.Variables = RequestVariables.ParseLines(variables.Text ?? "");
        project.Tests = tests.ToList();
    }

    private bool HasValidNumbers() =>
        int.TryParse(status.Text, out var code) && code is >= 100 and <= 599 &&
        int.TryParse(maxDuration.Text, out var duration) && duration is >= 1 and <= 300000;

    private void ShowTest()
    {
        loading = true;
        name.Text = active?.Name ?? "";
        method.SelectedItem = active?.Method ?? "GET";
        url.Text = active?.Url ?? "";
        headers.Text = active?.Headers ?? "";
        body.Text = active?.Body ?? "";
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
        loading = false;
    }

    private Task AddCheckAsync()
    {
        if (active is null) throw new InvalidOperationException("Select a test first.");
        var check = new ApiCheck();
        active.Checks.Add(check);
        checks.Add(check);
        checkList.SelectedItem = check;
        dirty = true;
        checkName.Focus();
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
        dirty = true;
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
        dirty = true;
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
        dirty = true;
        return Task.CompletedTask;
    }

    private void LoadProject(ApiProject value)
    {
        loading = true;
        project = value;
        active = null;
        tests.Clear();
        foreach (var test in project.Tests) tests.Add(test);
        projectName.Text = project.Name;
        baseUrl.Text = project.BaseUrl;
        variables.Text = string.Join('\n', project.Variables.Select(pair => $"{pair.Key}={pair.Value}"));
        privateVariables.Text = "";
        output.Text = "";
        FilterOperations();
        loading = false;
        testList.SelectedItem = tests.FirstOrDefault();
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
    }

    private async Task<bool> ConfirmDiscardAsync()
    {
        if (!dirty) return true;
        var decision = false;
        var dialog = new Window
        {
            Title = "Unsaved workspace",
            Width = 420,
            Height = 160,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var discard = new Button { Content = "Discard changes" };
        var keep = new Button { Content = "Keep editing" };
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
            Body = op.Body,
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
        if (active is null) throw new InvalidOperationException("Select a test first.");
        var removed = active;
        active = null;
        tests.Remove(removed);
        testList.SelectedItem = tests.FirstOrDefault();
        ShowTest();
        dirty = true;
        return Task.CompletedTask;
    }

    private void AddTest(ApiTest test)
    {
        tests.Add(test);
        testList.SelectedItem = test;
        dirty = true;
    }

    private Dictionary<string, string> GetVariables()
    {
        var values = new Dictionary<string, string>(project.Variables, StringComparer.Ordinal);
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
            if (entry.Key is string key && key.StartsWith("FETCHLY_VAR_", StringComparison.Ordinal) && entry.Value is string value)
                values[key["FETCHLY_VAR_".Length..]] = value;
        foreach (var pair in RequestVariables.ParseLines(privateVariables.Text ?? "")) values[pair.Key] = pair.Value;
        values["baseUrl"] = project.BaseUrl.TrimEnd('/');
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
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
            if (entry.Key is string key && key.StartsWith("FETCHLY_VAR_", StringComparison.Ordinal) && entry.Value is string { Length: > 0 } secret)
                yield return secret;
    }

    private string Redact(string value) => ResultPresentation.Redact(value, PrivateValues());

    private async Task RunAsync(bool collection)
    {
        Capture();
        if (runner is null) throw new InvalidOperationException("Fetchly execution dependency has not been configured.");
        var selected = collection ? tests.ToArray() : active is null ? [] : new[] { active };
        if (selected.Length == 0) throw new InvalidOperationException("Create or select a test first.");
        var values = GetVariables();
        foreach (var test in selected) FetchlyTestRunner.ValidateRequest(test, values);
        using var cancellation = new CancellationTokenSource();
        runCancellation = cancellation;
        cancel.IsEnabled = true;
        foreach (var control in new Control[] { name, method, url, headers, body, status, contains, jsonPath, jsonValue, maxDuration, variables, privateVariables, baseUrl, projectName, testList, operationList, checkList, checkName, checkKind, checkPath, checkExpected })
            control.IsEnabled = false;
        var report = new StringBuilder();
        var passed = 0;
        output.Text = "";
        try
        {
            foreach (var test in selected)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                message.Text = Redact($"Running {test.Name}...");
                var result = await runner.RunAsync(test, values, cancellation.Token);
                if (result.Passed) passed++;
                ResultPresentation.Append(report, result, PrivateValues());
                output.Text = report.ToString();
            }
            message.Text = $"{passed}/{selected.Length} passed. {selected.Length - passed} failed.";
        }
        finally
        {
            runCancellation = null;
            cancel.IsEnabled = false;
            foreach (var control in new Control[] { name, method, url, headers, body, status, contains, jsonPath, jsonValue, maxDuration, variables, privateVariables, baseUrl, projectName, testList, operationList, checkList, checkName, checkKind, checkPath, checkExpected })
                control.IsEnabled = true;
            ShowCheck();
        }
    }
}
