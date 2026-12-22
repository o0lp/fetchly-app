using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Fetchly.App.Core;

namespace Fetchly.App.Desktop;

public sealed class DesktopApp : Application
{
    public override void Initialize()
    {
        Themes.Register(this);
        RequestedThemeVariant = Themes.Find(UiSettings.Load(UiSettings.DefaultPath).Theme).Variant;
        Styles.Add(new FluentTheme());
        var styles = new Uri("avares://Fetchly.App.Desktop/Styles.axaml");
        Styles.Add(new StyleInclude(styles) { Source = styles });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            window.SetRunner(new FetchlyTestRunner());
            desktop.MainWindow = window;
            if (desktop.Args?.Contains("--smoke-test", StringComparer.Ordinal) == true)
            {
                window.Closed += (_, _) => Console.WriteLine("Fetchly desktop started and closed successfully.");
                window.Opened += (_, _) => Dispatcher.UIThread.Post(() =>
                {
                    window.Close();
                }, DispatcherPriority.Background);
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}
