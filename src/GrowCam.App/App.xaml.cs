using System.Windows;
using GrowCam.App.ViewModels;
using GrowCam.Core.Settings;

namespace GrowCam.App;

public partial class App : Application
{
    private sealed class MessageBoxDialogs : IDialogs
    {
        public bool Confirm(string message) => MessageBox.Show(message, "Grow cam", MessageBoxButton.OKCancel,
            MessageBoxImage.Question) == MessageBoxResult.OK;
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var options = Options(e.Args);
        var settings = AppSettings.Load(AppSettings.DefaultFile);
        if (options.TryGetValue("--root", out var root))
        {
            settings = settings with { DataRoot = root };
        }

        var services = AppServices.Real(new MessageBoxDialogs(), action => Dispatcher.BeginInvoke(action));
        var model = new MainViewModel(services, settings);
        var window = new MainWindow(model, services.SystemDrive);
        MainWindow = window;
        model.Open();

        if (options.TryGetValue("--screenshot", out var file))
        {
            try
            {
                _ = int.TryParse(options.GetValueOrDefault("--index"), out var index);
                _ = int.TryParse(options.GetValueOrDefault("--select"), out var select);
                await Screenshot.TakeAsync(window, model, file, options.GetValueOrDefault("--view", "main"), index,
                    select);
                Shutdown(0);
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error.Message);
                Shutdown(1);
            }
            return;
        }

        // Something unforeseen should be told to the user, not close the window under their hands.
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(args.Exception.Message, "Grow cam", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        window.Show();
    }

    private static Dictionary<string, string> Options(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i + 1 < args.Length; i++)
        {
            if (args[i].StartsWith("--", StringComparison.Ordinal))
            {
                options[args[i]] = args[++i];
            }
        }
        return options;
    }
}
