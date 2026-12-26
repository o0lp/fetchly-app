using Avalonia.Controls;
using Fetchly.App.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Softly.Extensions;

namespace Fetchly.App.Desktop.Tests;

[TestClass]
public sealed class MainWindowTests : DesktopTest
{
    [TestMethod]
    public async Task EditsReachTheRequestThatIsSent()
    {
        var runner = new RecordingRunner();
        await OnWindowAsync(async window =>
        {
            Click(window, "+ New test");
            Find<TextBox>(window, "Test name").Text = "Upload a pet";
            Find<ComboBox>(window, "Method").SelectedItem = "POST";
            Find<TextBox>(window, "Request URL").Text = "https://example.com/pets";
            Find<ComboBox>(window, "Body type").SelectedItem = RequestBody.Form;
            Find<TextBox>(window, "Request body").Text = "name=Milo";
            OpenTab(window, "Auth");
            Find<ComboBox>(window, "Test auth type").SelectedItem = ApiAuth.Basic;
            Find<TextBox>(window, "Test Username").Text = "user";
            Find<TextBox>(window, "Test Password").Text = "{{password}}";
            Capture(window, "auth");
            OpenTab(window, "Options");
            Find<TextBox>(window, "Tags, separated by commas").Text = "smoke";
            Find<TextBox>(window, "Timeout (seconds)").Text = "5";
            Find<TextBox>(window, "Retries after a failure").Text = "2";
            Capture(window, "options");
            OpenTab(window, "Environment");
            Find<TextBox>(window, "Private overrides: name=value, kept in memory only").Text = "password=p";
            Click(window, "Run test");
            await WaitForAsync(window, "1/1 passed. 0 failed.");
        }, runner);

        var sent = runner.Sent.Single();
        $"{sent.Name} {sent.Method} {sent.BodyKind} {sent.Body}".IsEqualTo("Upload a pet POST Form name=Milo");
        $"{sent.Auth.Kind} {sent.Auth.Username} {sent.Auth.Password}".IsEqualTo("Basic user {{password}}");
        $"{sent.TimeoutSeconds} {sent.Retries} {sent.Tags}".IsEqualTo("5 2 smoke");
    }

    [TestMethod]
    public async Task WorkspaceSignInAppliesToTestsThatInheritIt()
    {
        var runner = new RecordingRunner();
        await OnWindowAsync(async window =>
        {
            Click(window, "+ New test");
            OpenTab(window, "Environment");
            Find<ComboBox>(window, "Workspace auth type").SelectedItem = ApiAuth.Bearer;
            Find<TextBox>(window, "Workspace Token").Text = "shared";
            Capture(window, "environment");
            Click(window, "Run test");
            await WaitForAsync(window, "1/1 passed. 0 failed.");
        }, runner);
        $"{runner.Sent.Single().Auth.Kind} {runner.Sent.Single().Auth.Token}".IsEqualTo("Bearer token shared");
    }

    [TestMethod]
    public async Task ACollectionSkipsTestsThatAreOffAndShowsTheFailedRow()
    {
        var runner = new RecordingRunner((_, variables) => variables.GetValueOrDefault("id") != "2");
        await OnWindowAsync(async window =>
        {
            Click(window, "+ New test");
            Find<TextBox>(window, "Test name").Text = "Each pet";
            OpenTab(window, "Options");
            Find<TextBox>(window, "Data table: variable names in the first row, then one run per row").Text = "id\n1\n2\n3";
            Click(window, "+ New test");
            Find<TextBox>(window, "Test name").Text = "Not ready";
            Find<CheckBox>(window, "Include in collection runs").IsChecked = false;
            var list = Find<ListBox>(window, "Tests");
            list.SelectedIndex = 0;
            Find<CheckBox>(window, "Include in collection runs").IsChecked.IsEqualTo(true);
            Click(window, "Run collection");
            await WaitForAsync(window, "0/1 passed. 1 failed. 1 skipped.");
            var text = VisibleText(window);
            text.ContainsText("2 of 3 data rows passed");
            text.ContainsText("Failed: Each pet [2: 2]");
            Capture(window, "data-rows");
        }, runner);
        runner.Sent.Count.IsEqualTo(3);
    }

    [TestMethod]
    public async Task InvalidOptionsStopTheRunWithAMessage()
    {
        var runner = new RecordingRunner();
        await OnWindowAsync(async window =>
        {
            Click(window, "+ New test");
            Find<TextBox>(window, "Timeout (seconds)").Text = "0";
            Click(window, "Run test");
            await WaitForAsync(window, "Timeout must be 1 to 300 seconds");
        }, runner);
        runner.Sent.Count.IsEqualTo(0);
    }

    [TestMethod]
    public async Task AReportNeedsAResult() => await OnWindowAsync(async window =>
    {
        Click(window, "Report");
        await WaitForAsync(window, "Run a test first.");
    });
}
