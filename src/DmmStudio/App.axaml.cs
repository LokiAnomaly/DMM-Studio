using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace DmmStudio;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            desktop.MainWindow = window;
            if (desktop.Args?.Contains("--smoke-test") == true)
            {
                window.Opened += (_, _) =>
                {
                    Console.Error.WriteLine($"Transparency: requested {string.Join(", ", window.TransparencyLevelHint)}; actual {window.ActualTransparencyLevel}.");
                    Dispatcher.UIThread.Post(() => desktop.Shutdown());
                };
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
