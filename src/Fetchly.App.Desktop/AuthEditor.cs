using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Fetchly.App.Core;

namespace Fetchly.App.Desktop;

/// <summary>Edits how a test or a workspace signs in. Only the fields of the selected type are shown.</summary>
internal sealed class AuthEditor : StackPanel
{
    private readonly ComboBox kind = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel fields = new() { Spacing = 14 };
    private readonly string owner;
    private ApiAuth auth = new();
    private bool loading;

    /// <summary>Raised after a person changed a value.</summary>
    public event Action? Edited;

    public AuthEditor(string owner, bool canInherit)
    {
        this.owner = owner;
        Spacing = 14;
        kind.ItemsSource = canInherit ? ApiAuth.Kinds.Prepend(ApiAuth.Inherit).ToArray() : ApiAuth.Kinds;
        Children.Add(MainWindow.Label($"{owner} auth type", kind));
        Children.Add(fields);
        kind.SelectionChanged += (_, _) =>
        {
            if (loading || kind.SelectedItem is not string selected) return;
            auth.Kind = selected;
            ShowFields();
            Edited?.Invoke();
        };
    }

    public void Show(ApiAuth value)
    {
        loading = true;
        auth = value;
        kind.SelectedItem = value.Kind;
        ShowFields();
        loading = false;
    }

    private void ShowFields()
    {
        fields.Children.Clear();
        switch (auth.Kind)
        {
            case ApiAuth.Inherit:
                fields.Children.Add(MainWindow.Note("Uses the sign-in of the workspace, which is set in the Environment tab. An Authorization header on this test replaces it."));
                break;
            case ApiAuth.Bearer:
                Add("Token", "{{token}}", auth.Token, value => auth.Token = value);
                break;
            case ApiAuth.Basic:
                Add("Username", "user", auth.Username, value => auth.Username = value);
                Add("Password", "{{password}}", auth.Password, value => auth.Password = value);
                break;
            case ApiAuth.ApiKey:
                Add("Key name", "X-API-Key", auth.KeyName, value => auth.KeyName = value);
                Add("Key value", "{{apiKey}}", auth.KeyValue, value => auth.KeyValue = value);
                AddCheckBox("Send in the query string instead of a header", auth.KeyInQuery, value => auth.KeyInQuery = value);
                break;
            case ApiAuth.ClientCredentials:
                Add("Token URL", "https://login.example.com/oauth/token", auth.TokenUrl, value => auth.TokenUrl = value);
                Add("Client ID", "{{clientId}}", auth.ClientId, value => auth.ClientId = value);
                Add("Client secret", "{{clientSecret}}", auth.ClientSecret, value => auth.ClientSecret = value);
                Add("Scope (optional)", "read write", auth.Scope, value => auth.Scope = value);
                AddCheckBox("Send the client ID and secret in the form body", auth.CredentialsInBody, value => auth.CredentialsInBody = value);
                break;
        }
        if (auth.Kind is not (ApiAuth.Inherit or ApiAuth.None))
            fields.Children.Add(MainWindow.Note("These values are saved in the project as plain text. Use {{name}} with a private override for anything secret."));
    }

    private void Add(string label, string hint, string value, Action<string> changed)
    {
        var input = MainWindow.Input(hint, mono: true);
        input.Text = value;
        fields.Children.Add(MainWindow.Label(label, input));
        AutomationProperties.SetName(input, $"{owner} {label}");
        input.PropertyChanged += (_, args) =>
        {
            if (args.Property != TextBox.TextProperty) return;
            changed(input.Text ?? "");
            Edited?.Invoke();
        };
    }

    private void AddCheckBox(string label, bool value, Action<bool> changed)
    {
        var box = new CheckBox { Content = label, IsChecked = value };
        box.IsCheckedChanged += (_, _) =>
        {
            changed(box.IsChecked == true);
            Edited?.Invoke();
        };
        fields.Children.Add(box);
    }
}
