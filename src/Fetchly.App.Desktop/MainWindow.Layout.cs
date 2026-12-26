using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Fetchly.App.Core;

namespace Fetchly.App.Desktop;

public sealed partial class MainWindow
{
    private const double StackedWidth = 1120;
    private static readonly string[] Methods = ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS", "TRACE"];

    private readonly ObservableCollection<ApiOperation> operations = [];
    private readonly ObservableCollection<TestRow> visibleRows = [];
    private readonly ObservableCollection<ApiCheck> checks = [];
    private readonly List<Control> busyControls = [];

    private readonly TextBox source = Input("https://example.com/openapi.json");
    private readonly TextBox curl = Input("curl https://api.example.com/items", true, true);
    private readonly TextBox search = Input("Filter operations");
    private readonly TextBox testSearch = Input("Filter tests");
    private readonly TextBox projectName = Input("Project name");
    private readonly TextBox baseUrl = Input("https://api.example.com", mono: true);
    private readonly TextBox name = Input("Test name");
    private readonly ComboBox method = new() { ItemsSource = Methods, SelectedIndex = 0, MinWidth = 104 };
    private readonly TextBox url = Input("{{baseUrl}}/resource?query=value", mono: true);
    private readonly TextBox headers = Input("Content-Type: application/json", true, true);
    private readonly TextBox body = Input("Request body", true, true);
    private readonly TextBox status = Input("200", mono: true);
    private readonly TextBox contains = Input("Optional response text");
    private readonly TextBox jsonPath = Input("$.data.id", mono: true);
    private readonly TextBox jsonValue = Input("42 or \"ready\"", mono: true);
    private readonly TextBox maxDuration = Input("5000", mono: true);
    private readonly TextBox variables = Input("tenant=demo\nresourceId=123", true, true);
    private readonly TextBox privateVariables = Input("token=... (memory only)", true, true);
    private readonly TextBox captures = Input("petId = $.id\nsession = header X-Session", true, true);
    private readonly TextBlock captureCount = new();
    private readonly ComboBox bodyKind = new() { ItemsSource = RequestBody.Kinds, SelectedIndex = 0, MinWidth = 160 };
    private readonly TextBlock bodyHint = Note("");
    private readonly AuthEditor testAuth = new("Test", true);
    private readonly AuthEditor workspaceAuth = new("Workspace", false);
    private readonly CheckBox enabled = new() { Content = "Include in collection runs" };
    private readonly TextBox tags = Input("smoke, orders");
    private readonly TextBox timeout = Input("30", mono: true);
    private readonly TextBox retries = Input("0", mono: true);
    private readonly TextBox retryDelay = Input("1000", mono: true);
    private readonly TextBox data = Input("petId,expected\n1,Milo\n2,Otis", true, true);
    private readonly TextBox environmentName = Input("Environment name");
    private readonly ComboBox environmentPicker = new() { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(12, 10, 12, 0) };
    private readonly ListBox checkList = new() { MinHeight = 76, MaxHeight = 210, Padding = new Thickness(4) };
    private readonly TextBlock noChecks = Note("Named checks assert on the status, duration, text or JSON values in the response. Every check must pass.");
    private readonly StackPanel checkEditor = new() { Spacing = 14 };
    private readonly TextBox checkName = Input("Check name");
    private readonly ComboBox checkKind = new() { ItemsSource = ApiCheck.Kinds, SelectedIndex = 3, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox checkPath = Input("$.data.id", mono: true);
    private readonly TextBox checkExpected = Input("Expected value", true, true);
    private readonly TextBlock message = new() { Text = "Ready. Import an API or create a test.", TextWrapping = TextWrapping.Wrap, Classes = { "muted" } };
    private readonly TextBlock serverLabel = new() { TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 360, Margin = new Thickness(18, 0, 0, 0), Classes = { "muted" } };
    private readonly TextBlock operationDetail = new() { TextWrapping = TextWrapping.Wrap, Classes = { "muted" } };
    private readonly TextBlock workspaceLabel = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Classes = { "strong" } };
    private readonly TextBlock unsavedLabel = new() { Text = "Unsaved changes", VerticalAlignment = VerticalAlignment.Center, IsVisible = false, Classes = { "muted" } };
    private readonly TextBlock testCount = new();
    private readonly TextBlock operationCount = new();
    private readonly TextBlock headerCount = new();
    private readonly TextBlock checkCount = new();
    private readonly TextBlock lineNumbers = new() { Text = "1", TextAlignment = TextAlignment.Right, LineHeight = 20, Margin = new Thickness(0, 9, 4, 0), MinWidth = 32, Classes = { "mono", "muted" } };
    private readonly StackPanel checkSummary = new();
    private readonly ListBox operationList = new() { Margin = new Thickness(8, 0) };
    private readonly ListBox testList = new() { Margin = new Thickness(8, 0) };
    private readonly Button cancel = new() { Content = "Cancel run", IsVisible = false, Classes = { "outline" } };
    private readonly ComboBox themePicker = new() { ItemsSource = Themes.All, MinWidth = 124, VerticalAlignment = VerticalAlignment.Center };
    private readonly ResultsView results = new();
    private readonly TabControl sidebarTabs = new() { Classes = { "segments" } };
    private readonly TabControl editorTabs = new();
    private readonly Grid panes = new();
    private readonly Grid editor = new() { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 12, Margin = new Thickness(18, 14, 12, 0) };
    private readonly GridSplitter resultsSplitter = new();
    private readonly Control[] testFields;
    private Button runCollection = null!;
    private Border sidebar = null!;
    private Flyout importFlyout = null!;
    private bool? stacked;

    public MainWindow()
    {
        Title = "Fetchly";
        Width = 1440;
        Height = 900;
        MinWidth = 800;
        MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        ConfigureLists();
        var header = BuildHeader();
        sidebar = BuildSidebar();
        testFields = BuildEditor();
        panes.Children.Add(sidebar);
        panes.Children.Add(At(new GridSplitter { Width = 5, ResizeDirection = GridResizeDirection.Columns }, 1));
        panes.Children.Add(At(editor, 2));
        panes.Children.Add(resultsSplitter);
        panes.Children.Add(results);
        ArrangePanes(false);

        var footer = new Border
        {
            Classes = { "footer" },
            Child = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { message, At(serverLabel, 1) } }
        };
        Content = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            Children = { header, At(panes, row: 1), At(footer, row: 2) }
        };
        WireEvents();
        LoadProject(new ApiProject());
    }

    private void ConfigureLists()
    {
        operationList.ItemsSource = operations;
        testList.ItemsSource = visibleRows;
        checkList.ItemsSource = checks;
        environmentPicker.ItemsSource = environmentNames;
        operationList.ItemTemplate = new FuncDataTemplate<ApiOperation>((operation, _) => operation is null ? null : OperationItem(operation));
        testList.ItemTemplate = new FuncDataTemplate<TestRow>((_, _) => TestItem());
        checkList.ItemTemplate = new FuncDataTemplate<ApiCheck>((_, _) => new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 10,
            Children =
            {
                Trimmed(nameof(ApiCheck.Name)),
                At(new TextBlock { [!TextBlock.TextProperty] = new Binding(nameof(ApiCheck.Kind)), Classes = { "muted" } }, 1)
            }
        });
        method.ItemTemplate = new FuncDataTemplate<string>((value, _) => Verb(value ?? ""));
        themePicker.ItemTemplate = new FuncDataTemplate<AppTheme>((theme, _) => theme is null ? null : ThemeItem(theme));
    }

    private static TextBlock Trimmed(string path) => new()
    {
        [!TextBlock.TextProperty] = new Binding(path),
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static string VerbClass(string? verb) => verb switch
    {
        "GET" => "get",
        "POST" => "post",
        "PUT" or "PATCH" => "put",
        "DELETE" => "delete",
        _ => "other"
    };

    private static TextBlock Verb(string verb) => new() { Text = verb, Classes = { "verb", VerbClass(verb) } };

    private static Control TestItem()
    {
        var dot = new Border { Classes = { "dot" }, VerticalAlignment = VerticalAlignment.Center };
        foreach (var state in new[] { RunState.Running, RunState.Passed, RunState.Failed })
            dot.BindClass(state.ToString().ToLowerInvariant(), new Binding(nameof(TestRow.State))
            {
                Converter = new FuncValueConverter<RunState, bool>(value => value == state)
            }, null!);
        var verb = new TextBlock { [!TextBlock.TextProperty] = new Binding(nameof(TestRow.Method)), Classes = { "verb" } };
        foreach (var kind in new[] { "get", "post", "put", "delete" })
            verb.BindClass(kind, new Binding(nameof(TestRow.Method))
            {
                Converter = new FuncValueConverter<string?, bool>(value => VerbClass(value) == kind)
            }, null!);
        dot.BindClass("off", new Binding(nameof(TestRow.IsOff)), null!);
        var title = Trimmed(nameof(TestRow.Title));
        title.BindClass("off", new Binding(nameof(TestRow.IsOff)), null!);
        var item = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("17,56,*"),
            Background = Brushes.Transparent,
            Children = { dot, At(verb, 1), At(title, 2) }
        };
        item[!ToolTip.TipProperty] = new Binding(nameof(TestRow.StateText));
        item[!AutomationProperties.HelpTextProperty] = new Binding(nameof(TestRow.StateText));
        return item;
    }

    private static Control OperationItem(ApiOperation operation)
    {
        var item = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("60,*"),
            Background = Brushes.Transparent,
            Children =
            {
                Verb(operation.Method),
                At(new TextBlock { Text = operation.Path, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }, 1)
            }
        };
        ToolTip.SetTip(item, operation.Summary.Length > 0 ? operation.Summary : operation.Path);
        return item;
    }

    private static StackPanel ThemeItem(AppTheme theme)
    {
        var swatch = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var color in new[] { theme.Palette.Background, theme.Palette.Accent })
            swatch.Children.Add(new Rectangle { Width = 9, Height = 14, Fill = new SolidColorBrush(Color.Parse(color)) });
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                new Border { Child = swatch, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center },
                new TextBlock { Text = theme.Name, VerticalAlignment = VerticalAlignment.Center }
            }
        };
    }

    private Border BuildHeader()
    {
        var import = new Button { Content = "Import API", Classes = { "outline" }, Margin = new Thickness(6, 0) };
        busyControls.Add(import);
        importFlyout = new Flyout
        {
            Placement = PlacementMode.BottomEdgeAlignedRight,
            Content = new StackPanel
            {
                Width = 380,
                Margin = new Thickness(6),
                Spacing = 12,
                Children =
                {
                    Label("URL of an OpenAPI file or Postman collection", source),
                    Row(Styled(Action("Import URL", () => { importFlyout.Hide(); return ImportUrlAsync(); }), "primary"),
                        Styled(Action("Choose a file", () => { importFlyout.Hide(); return ImportFileAsync(); }), "outline")),
                    Note("OpenAPI 3, Swagger 2.0 and Postman collections. Importing replaces the current workspace."),
                    Label("cURL command", curl),
                    Row(Styled(Action("Add as test", ImportCurlAsync), "outline"))
                }
            }
        };
        curl.Height = 96;
        curl.TextWrapping = TextWrapping.Wrap;
        import.Flyout = importFlyout;
        AutomationProperties.SetName(themePicker, "Theme");
        ToolTip.SetTip(themePicker, "Theme");
        runCollection = Styled(Action("Run collection", () => RunAsync(true)), "primary");
        ToolTip.SetTip(runCollection, "Run every test (Ctrl+Shift+Enter)");

        var save = Action("Save", SaveProjectAsync);
        ToolTip.SetTip(save, "Save project (Ctrl+S)");
        var report = Action("Report", SaveReportAsync);
        ToolTip.SetTip(report, "Save the latest results as HTML or JUnit XML");
        var support = Action("Support Fetchly", OpenSupportPageAsync);
        ToolTip.SetTip(support, "Support Fetchly with a one-time or monthly sponsorship");
        return new Border
        {
            Classes = { "header" },
            Child = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
                Children =
                {
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal, Spacing = 9, Margin = new Thickness(4, 0, 18, 0),
                        Children =
                        {
                            new Border { Classes = { "logo" }, VerticalAlignment = VerticalAlignment.Center },
                            new TextBlock { Text = "Fetchly", FontSize = 15, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center }
                        }
                    },
                    At(new DockPanel { HorizontalSpacing = 12, LastChildFill = false, ClipToBounds = true, Children = { workspaceLabel, unsavedLabel } }, 1),
                    At(new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Children =
                        {
                            Action("New", NewWorkspaceAsync), Action("Open", OpenProjectAsync), save,
                            Action("Save as", () => SaveProjectAsync(true)), report, import, themePicker, support,
                            new Panel { Margin = new Thickness(6, 0, 0, 0), Children = { runCollection, cancel } }
                        }
                    }, 2)
                }
            }
        };
    }

    private Border BuildSidebar()
    {
        sidebarTabs.ItemsPanel = new FuncTemplate<Panel?>(() => new UniformGrid { Rows = 1, Margin = new Thickness(10, 8, 10, 6) });
        testSearch.Margin = search.Margin = new Thickness(12, 0, 12, 8);
        var newTest = Styled(Action("+ New test", NewTestAsync), "outline");
        newTest.HorizontalAlignment = HorizontalAlignment.Stretch;
        newTest.Margin = new Thickness(12);
        var create = Styled(Action("Create test", CreateFromOperationAsync), "outline");
        create.HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(testSearch, "Filter tests");
        AutomationProperties.SetName(search, "Filter operations");
        AutomationProperties.SetName(testList, "Tests");
        AutomationProperties.SetName(operationList, "API operations");

        sidebarTabs.Items.Add(new TabItem
        {
            Header = Counted("Tests", testCount),
            Content = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Children = { testSearch, At(testList, row: 1), At(newTest, row: 2) } }
        });
        sidebarTabs.Items.Add(new TabItem
        {
            Header = Counted("Operations", operationCount),
            Content = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,*,Auto"),
                Children =
                {
                    search, At(operationList, row: 1),
                    At(new StackPanel { Margin = new Thickness(12), Spacing = 10, Children = { operationDetail, create } }, row: 2)
                }
            }
        });
        AutomationProperties.SetName(environmentPicker, "Active environment");
        ToolTip.SetTip(environmentPicker, "Active environment");
        busyControls.Add(environmentPicker);
        testList.ContextMenu = new ContextMenu
        {
            Items =
            {
                MenuAction("Move up", () => MoveTestAsync(-1)), MenuAction("Move down", () => MoveTestAsync(1)),
                new Separator(), MenuAction("Duplicate", DuplicateAsync), MenuAction("Delete", DeleteAsync)
            }
        };
        return new Border
        {
            Classes = { "sidebar" },
            Child = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { environmentPicker, At(sidebarTabs, row: 1) } }
        };
    }

    private MenuItem MenuAction(string text, Func<Task> action)
    {
        var item = new MenuItem { Header = text };
        item.Click += async (_, _) => await GuardAsync(action);
        return item;
    }

    /// <summary>Builds the centre pane and returns the parts that need a selected test.</summary>
    private Control[] BuildEditor()
    {
        name.Classes.Add("bare");
        name.Classes.Add("title");
        url.Classes.Add("bare");
        method.BorderThickness = new Thickness(0);
        AutomationProperties.SetName(name, "Test name");
        AutomationProperties.SetName(method, "Method");
        AutomationProperties.SetName(url, "Request URL");
        var run = Styled(Action("Run test", () => RunAsync(false)), "primary");
        ToolTip.SetTip(run, "Run this test (Ctrl+Enter)");

        var titleBar = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"),
            Margin = new Thickness(-9, 0, 0, 0),
            Children = { name, At(Action("Copy cURL", CopyCurlAsync), 1), At(Action("Duplicate", DuplicateAsync), 2), At(Action("Delete", DeleteAsync), 3) }
        };
        var urlBar = new Border
        {
            Classes = { "urlbar" },
            Child = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Children = { method, At(url, 1), At(run, 2) } }
        };

        body.LineHeight = 20;
        body.MinHeight = 150;
        body.Classes.Add("bare");
        AutomationProperties.SetName(body, "Request body");
        bodyHint.IsVisible = false;
        var bodyTab = Stack(
            Label("Body type", bodyKind),
            bodyHint,
            new Border
            {
                Classes = { "card" },
                Child = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Children = { lineNumbers, At(body, 1) } }
            },
            SectionTitle("Checks", Styled(Action("+ Add check", AddCheckAsync), "outline")),
            new Border { Classes = { "card" }, Child = checkSummary });

        headers.MinHeight = 170;
        var headersTab = Stack(Label("One Name: value per line", headers),
            Note("Use {{name}} for variables, for example Authorization: Bearer {{token}} with a private override."));

        var authTab = Stack(testAuth);
        data.MinHeight = 120;
        var optionsTab = Stack(
            enabled,
            Label("Tags, separated by commas", tags),
            Columns(Label("Timeout (seconds)", timeout), Label("Retries after a failure", retries)),
            Label("Delay before a retry (ms)", retryDelay),
            Note("Retries suit systems that need a moment to become consistent. A retry sends the request again, so use it with care for requests that change data. Results show how often a test was sent."),
            Label("Data table: variable names in the first row, then one run per row", data),
            Note("Values are separated by commas. Put a value in double quotes when it contains a comma or a line break. Use a column as {{name}}. It replaces a variable with the same name."));

        var checksTab = Stack(
            Columns(Label("Expected HTTP status", status), Label("Maximum duration (ms)", maxDuration)),
            Label("Response must contain (optional, case-sensitive)", contains),
            Columns(Label("JSON path (optional)", jsonPath), Label("Expected JSON value", jsonValue)),
            SectionTitle("Named checks", Styled(Action("+ Add check", AddCheckAsync), "outline")),
            noChecks,
            checkEditor);
        checkEditor.Children.AddRange([
            new Border { Classes = { "card" }, Child = checkList },
            Row(Action("Duplicate", DuplicateCheckAsync), Action("Remove", RemoveCheckAsync),
                Action("Move up", () => MoveCheckAsync(-1)), Action("Move down", () => MoveCheckAsync(1))),
            Columns(Label("Check name", checkName), Label("Check type", checkKind)),
            Columns(Label("JSON path or header name", checkPath), Label("Expected value", checkExpected)),
            Note("Paths look like $.items[0].id or $['odd name']. Contains tests a string or an array item; matches takes a regular expression. JSON types: object, array, string, number, boolean, null. Exists and missing ignore the expected value. JSON schema takes a schema as the expected value. Every check must pass.")]);
        checkExpected.MaxHeight = 220;
        AutomationProperties.SetName(checkList, "Named checks");

        captures.MinHeight = 120;
        var capturesTab = Stack(Label("One name = source per line", captures),
            Note("Use a JSON path ($.data.id) or a response header (header Location). Later tests can use the value as {{name}}; tests run from top to bottom. A missing value fails this test."),
            Note("Captured values stay in memory and are cleared by the next collection run or an environment change. They are not masked in results."));

        variables.MinHeight = 120;
        privateVariables.MinHeight = 90;
        privateVariables.PasswordChar = '*';
        var showPrivate = new CheckBox { Content = "Show private overrides" };
        showPrivate.IsCheckedChanged += (_, _) => privateVariables.PasswordChar = showPrivate.IsChecked == true ? '\0' : '*';
        var environmentTab = Stack(
            Label("Workspace name", projectName),
            SectionTitle("Active environment", Row(Styled(Action("+ Add", AddEnvironmentAsync), "outline"), Action("Remove", RemoveEnvironmentAsync))),
            Columns(Label("Environment name", environmentName), Label("Base URL", baseUrl)),
            Label("Shared variables: name=value, saved with the project", variables),
            Label("Private overrides: name=value, kept in memory only", privateVariables),
            showPrivate,
            SectionTitle("Workspace sign-in"),
            workspaceAuth,
            Note("Use {{name}} in URLs, headers and bodies. {{baseUrl}} is provided automatically. Private overrides win over FETCHLY_VAR_name environment variables, which win over shared variables. Other environments override the variables of Default."),
            Note("Generated on each use: {{$guid}}, {{$timestamp}}, {{$isoTimestamp}}, {{$randomInt}}."),
            Note("Projects are plain text. Keep real credentials in private overrides, never in requests or shared variables."));

        editorTabs.Items.Add(new TabItem { Header = "Body", Content = new ScrollViewer { Content = bodyTab } });
        editorTabs.Items.Add(new TabItem { Header = Counted("Headers", headerCount), Content = new ScrollViewer { Content = headersTab } });
        editorTabs.Items.Add(new TabItem { Header = "Auth", Content = new ScrollViewer { Content = authTab } });
        editorTabs.Items.Add(new TabItem { Header = Counted("Checks", checkCount), Content = new ScrollViewer { Content = checksTab } });
        editorTabs.Items.Add(new TabItem { Header = Counted("Captures", captureCount), Content = new ScrollViewer { Content = capturesTab } });
        editorTabs.Items.Add(new TabItem { Header = "Options", Content = new ScrollViewer { Content = optionsTab } });
        editorTabs.Items.Add(new TabItem { Header = "Environment", Content = new ScrollViewer { Content = environmentTab } });

        editor.Children.Add(titleBar);
        editor.Children.Add(At(urlBar, row: 1));
        editor.Children.Add(At(editorTabs, row: 2));
        return [titleBar, urlBar, bodyTab, headersTab, authTab, checksTab, capturesTab, optionsTab];
    }

    /// <summary>Results sit beside the editor, or below it when the window is narrow.</summary>
    private void ArrangePanes(bool stack)
    {
        if (stacked == stack) return;
        stacked = stack;
        panes.ColumnDefinitions = new ColumnDefinitions(stack ? "250,5,*" : "272,5,*,5,440");
        panes.RowDefinitions = new RowDefinitions(stack ? "3*,5,2*" : "*");
        panes.ColumnDefinitions[2].MinWidth = 320;
        Grid.SetRowSpan(sidebar, stack ? 3 : 1);
        Grid.SetRowSpan(panes.Children[1], stack ? 3 : 1);
        At(resultsSplitter, stack ? 2 : 3, stack ? 1 : 0);
        At(results, stack ? 2 : 4, stack ? 2 : 0);
        resultsSplitter.ResizeDirection = stack ? GridResizeDirection.Rows : GridResizeDirection.Columns;
        resultsSplitter.Width = stack ? double.NaN : 5;
        resultsSplitter.Height = stack ? 5 : double.NaN;
        resultsSplitter.HorizontalAlignment = HorizontalAlignment.Stretch;
        resultsSplitter.VerticalAlignment = VerticalAlignment.Stretch;
        results.BorderThickness = stack ? new Thickness(0, 1, 0, 0) : new Thickness(1, 0, 0, 0);
        unsavedLabel.Text = stack ? "*" : "Unsaved changes";
    }

    private void WireEvents()
    {
        SizeChanged += (_, args) => ArrangePanes(args.NewSize.Width < StackedWidth);
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);
        source.KeyDown += async (_, args) =>
        {
            if (args.Key != Key.Enter) return;
            args.Handled = true;
            importFlyout.Hide();
            await GuardAsync(ImportUrlAsync);
        };
        themePicker.SelectedItem = Themes.All.First(theme => theme.Variant == Application.Current?.RequestedThemeVariant);
        themePicker.SelectionChanged += (_, _) => ApplyTheme();
        operationList.SelectionChanged += (_, _) => operationDetail.Text = operationList.SelectedItem is ApiOperation op
            ? string.Join('\n', new[] { $"{op.Tag}: {op.Summary}", string.Join(", ", op.Parameters) }.Where(line => line.Length > 0))
            : "";
        operationList.DoubleTapped += async (_, _) => await GuardAsync(CreateFromOperationAsync);
        testList.SelectionChanged += (_, _) => SelectTest();
        checkList.SelectionChanged += (_, _) =>
        {
            if (loading) return;
            activeCheck = checkList.SelectedItem as ApiCheck;
            ShowCheck();
        };
        foreach (var field in new[] { checkName, checkPath, checkExpected })
            OnEdit(field, () =>
            {
                if (activeCheck is null) return;
                activeCheck.Name = checkName.Text ?? "";
                activeCheck.Path = checkPath.Text ?? "";
                activeCheck.Expected = checkExpected.Text ?? "";
                TestEdited();
            });
        checkKind.SelectionChanged += (_, _) =>
        {
            if (loading || activeCheck is null || checkKind.SelectedItem is not string kind) return;
            activeCheck.Kind = kind;
            // A JSON path is never a header name, so start the other form afresh.
            if (kind.StartsWith("Header ", StringComparison.Ordinal) == (checkPath.Text ?? "").StartsWith('$'))
                checkPath.Text = kind.StartsWith("Header ", StringComparison.Ordinal) ? "" : "$";
            TestEdited();
        };
        search.TextChanged += (_, _) => FilterOperations();
        testSearch.TextChanged += (_, _) => FilterTests();
        foreach (var field in new[] { url, headers, body, captures, status, contains, jsonPath, jsonValue, maxDuration, timeout, retries, retryDelay, data })
            OnEdit(field, () => { CaptureStrings(); TestEdited(); });
        foreach (var field in new[] { name, projectName })
            OnEdit(field, () => { dirty = true; CaptureStrings(); activeRow?.DetailsChanged(); });
        foreach (var field in new[] { variables, baseUrl })
            OnEdit(field, () => { dirty = true; CaptureStrings(); EnvironmentEdited(); });
        OnEdit(privateVariables, EnvironmentEdited);
        OnEdit(environmentName, RenameEnvironment);
        environmentPicker.SelectionChanged += (_, _) => SwitchEnvironment();
        OnEdit(tags, () => { dirty = true; CaptureStrings(); });
        enabled.IsCheckedChanged += (_, _) =>
        {
            if (loading) return;
            dirty = true;
            CaptureStrings();
            activeRow?.DetailsChanged();
        };
        bodyKind.SelectionChanged += (_, _) =>
        {
            ShowBodyHint();
            if (loading) return;
            CaptureStrings();
            TestEdited();
        };
        testAuth.Edited += TestEdited;
        workspaceAuth.Edited += () => { dirty = true; EnvironmentEdited(); };
        method.SelectionChanged += (_, _) =>
        {
            if (loading) return;
            CaptureStrings();
            activeRow?.DetailsChanged();
            TestEdited();
        };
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
    }

    private void OnEdit(TextBox field, Action edited) => field.PropertyChanged += (_, args) =>
    {
        if (!loading && args.Property == TextBox.TextProperty) edited();
    };

    private async void OnShortcut(object? sender, KeyEventArgs args)
    {
        // Command is the usual modifier on macOS.
        var command = args.KeyModifiers & ~KeyModifiers.Shift;
        if (command is not (KeyModifiers.Control or KeyModifiers.Meta)) return;
        var shift = args.KeyModifiers.HasFlag(KeyModifiers.Shift);
        Func<Task>? action = args.Key switch
        {
            Key.Enter => () => RunAsync(shift),
            Key.S => () => SaveProjectAsync(shift),
            Key.O when !shift => OpenProjectAsync,
            _ => null
        };
        if (action is null) return;
        args.Handled = true;
        await GuardAsync(action);
    }

    private void ShowBodyHint()
    {
        var kind = bodyKind.SelectedItem as string;
        bodyHint.IsVisible = kind != RequestBody.Raw;
        bodyHint.Text = kind == RequestBody.Multipart
            ? "Use one name=value field per line. Upload a file with name=@pets.csv, or name=@pets.csv;type=text/csv. Files are found in the folder of the saved project."
            : "Use one name=value field per line. Values are encoded when they are sent.";
    }

    private void ApplyTheme()
    {
        if (themePicker.SelectedItem is not AppTheme theme || Application.Current is not { } app) return;
        app.RequestedThemeVariant = theme.Variant;
        try { new UiSettings { Theme = theme.Name }.Save(UiSettings.DefaultPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            message.Text = "Theme changed for this session, but the preference could not be saved.";
        }
    }

    /// <summary>Mirrors the selected test's checks under the request body, always-on checks first.</summary>
    private void RefreshSummary()
    {
        headerCount.Text = $"{(active?.Headers ?? "").Split('\n').Count(line => line.Trim().Length > 0)}";
        captureCount.Text = $"{(active?.Captures ?? "").Split('\n').Count(line => line.Trim().Length > 0)}";
        lineNumbers.Text = string.Join('\n', Enumerable.Range(1, (body.Text ?? "").Count(character => character == '\n') + 1));
        checkSummary.Children.Clear();
        if (active is null)
        {
            checkCount.Text = "0";
            checkSummary.Children.Add(new TextBlock { Text = "Create or select a test to add checks.", Margin = new Thickness(12, 11), Classes = { "muted" } });
            return;
        }
        AddSummary("HTTP status", $"equals {active.ExpectedStatus}", null);
        AddSummary("Duration", $"at most {active.MaxDurationMs} ms", null);
        if (active.Contains.Length > 0) AddSummary("Response text", $"contains {active.Contains}", null);
        if (active.JsonPath.Length > 0) AddSummary("JSON value", $"{active.JsonPath} equals {active.JsonValue}", null);
        foreach (var check in active.Checks)
            AddSummary(check.Name, check.Kind switch
            {
                "HTTP status" => $"equals {check.Expected}",
                "Maximum duration" => $"at most {check.Expected} ms",
                "Response contains" => $"contains {check.Expected}",
                "JSON equals" => $"{check.Path} equals {check.Expected}",
                "JSON type" => $"{check.Path} is {check.Expected}",
                "JSON missing" => $"{check.Path} is missing",
                "JSON schema" => $"{check.Path} matches the schema",
                "JSON exists" or "Header exists" => $"{check.Path} exists",
                _ => $"{check.Path} {check.Kind[(check.Kind.IndexOf(' ') + 1)..]} {check.Expected}"
            }, check);
        checkCount.Text = $"{checkSummary.Children.Count}";
    }

    private void AddSummary(string title, string expectation, ApiCheck? check)
    {
        var button = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            MinHeight = 38,
            Content = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,*"),
                ColumnSpacing = 12,
                Children =
                {
                    new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis },
                    At(new TextBlock { Text = expectation, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Right, Classes = { "mono", "muted" } }, 1)
                }
            }
        };
        AutomationProperties.SetName(button, $"Edit check: {title}, {expectation}");
        button.Click += (_, _) =>
        {
            editorTabs.SelectedIndex = 2;
            if (check is not null) checkList.SelectedItem = check;
        };
        checkSummary.Children.Add(button);
    }

    internal static TextBox Input(string watermark, bool multiline = false, bool mono = false)
    {
        var input = new TextBox
        {
            PlaceholderText = watermark,
            AcceptsReturn = multiline,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinWidth = 80
        };
        if (mono) input.Classes.Add("mono");
        return input;
    }

    internal static TextBlock Note(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Classes = { "muted" } };

    private static StackPanel Stack(params Control[] children)
    {
        var panel = new StackPanel { Spacing = 14, Margin = new Thickness(0, 14, 6, 18) };
        panel.Children.AddRange(children);
        return panel;
    }

    internal static StackPanel Label(string text, Control child)
    {
        AutomationProperties.SetName(child, text);
        return new() { Spacing = 5, Children = { new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, child } };
    }

    private static Grid Columns(Control left, Control right) => new()
    {
        ColumnDefinitions = new ColumnDefinitions("*,*"),
        ColumnSpacing = 12,
        Children = { left, At(right, 1) }
    };

    private static TextBlock SectionTitle(string text) => new() { Text = text, FontSize = 14, Margin = new Thickness(0, 8, 0, -4), Classes = { "strong" } };

    private static Grid SectionTitle(string text, Control action) => new()
    {
        ColumnDefinitions = new ColumnDefinitions("*,Auto"),
        Margin = new Thickness(0, 8, 0, -4),
        Children = { new TextBlock { Text = text, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Classes = { "strong" } }, At(action, 1) }
    };

    private static StackPanel Counted(string text, TextBlock count)
    {
        count.FontSize = 11;
        return new()
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children =
            {
                new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center },
                new Border { Classes = { "badge" }, VerticalAlignment = VerticalAlignment.Center, Child = count }
            }
        };
    }

    private static WrapPanel Row(params Control[] children)
    {
        var panel = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
        panel.Children.AddRange(children);
        return panel;
    }

    private static Button Styled(Button button, string style)
    {
        button.Classes.Add(style);
        return button;
    }

    internal static T At<T>(T control, int column = 0, int row = 0) where T : Control
    {
        Grid.SetColumn(control, column);
        Grid.SetRow(control, row);
        return control;
    }
}
