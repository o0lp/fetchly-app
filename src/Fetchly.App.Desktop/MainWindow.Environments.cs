using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Threading;
using Fetchly.App.Core;

namespace Fetchly.App.Desktop;

public sealed partial class MainWindow
{
    private readonly ObservableCollection<string> environmentNames = [];

    /// <summary>Shows an environment's settings. Null is the workspace default.</summary>
    private void ShowEnvironment(ApiEnvironment? selected)
    {
        var wasLoading = loading;
        loading = true;
        environment = selected;
        captured.Clear();
        environmentNames.Clear();
        environmentNames.Add(ApiEnvironment.DefaultName);
        foreach (var item in project.Environments) environmentNames.Add(item.Name);
        environmentPicker.SelectedIndex = SelectedEnvironmentIndex();
        environmentName.Text = selected?.Name ?? ApiEnvironment.DefaultName;
        environmentName.IsEnabled = selected is not null;
        baseUrl.Text = selected?.BaseUrl ?? project.BaseUrl;
        serverLabel.Text = baseUrl.Text;
        variables.Text = string.Join('\n', (selected?.Variables ?? project.Variables).Select(pair => $"{pair.Key}={pair.Value}"));
        loading = wasLoading;
    }

    private int SelectedEnvironmentIndex() => environment is null ? 0 : project.Environments.IndexOf(environment) + 1;

    private void SwitchEnvironment()
    {
        if (loading || environmentPicker.SelectedIndex < 0) return;
        var index = environmentPicker.SelectedIndex;
        try { Capture(); }
        catch (InvalidDataException ex)
        {
            loading = true;
            environmentPicker.SelectedIndex = SelectedEnvironmentIndex();
            loading = false;
            message.Text = $"Error: {Redact(ex.Message)}";
            message.Classes.Set("error", true);
            return;
        }
        ShowEnvironment(index == 0 ? null : project.Environments[index - 1]);
        EnvironmentEdited();
    }

    private void RenameEnvironment()
    {
        if (environment is null) return;
        environment.Name = environmentName.Text ?? "";
        dirty = true;
        loading = true;
        var index = SelectedEnvironmentIndex();
        environmentNames[index] = environment.Name;
        environmentPicker.SelectedIndex = index;
        loading = false;
    }

    /// <summary>Starts from the current base URL; variables fall back to the default environment.</summary>
    private Task AddEnvironmentAsync()
    {
        Capture();
        var number = project.Environments.Count + 1;
        while (project.Environments.Any(item => item.Name.Equals($"Environment {number}", StringComparison.OrdinalIgnoreCase))) number++;
        var added = new ApiEnvironment { Name = $"Environment {number}", BaseUrl = baseUrl.Text ?? "" };
        project.Environments.Add(added);
        ShowEnvironment(added);
        EnvironmentEdited();
        dirty = true;
        Dispatcher.UIThread.Post(() => { environmentName.Focus(); environmentName.SelectAll(); }, DispatcherPriority.Background);
        return Task.CompletedTask;
    }

    private Task RemoveEnvironmentAsync()
    {
        if (environment is null) throw new InvalidOperationException("The default environment cannot be removed.");
        project.Environments.Remove(environment);
        ShowEnvironment(null);
        EnvironmentEdited();
        dirty = true;
        return Task.CompletedTask;
    }

    private Task MoveTestAsync(int direction)
    {
        if (activeRow is null) throw new InvalidOperationException("Select a test first.");
        var row = activeRow;
        var index = rows.IndexOf(row);
        var target = index + direction;
        if (target < 0 || target >= rows.Count) return Task.CompletedTask;
        rows.RemoveAt(index);
        rows.Insert(target, row);
        FilterTests();
        testList.ScrollIntoView(row);
        dirty = true;
        return Task.CompletedTask;
    }
}
