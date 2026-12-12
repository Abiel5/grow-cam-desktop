using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using GrowCam.App;
using GrowCam.App.ViewModels;
using GrowCam.App.Views;
using GrowCam.Core.Data;
using GrowCam.Core.Ingest;
using GrowCam.Core.Settings;

namespace GrowCam.Tests;

/// <summary>
/// Loads the real window off screen, so that broken XAML, bindings that throw and keys that are
/// not routed show up without anyone looking. It cannot say whether the screen looks right.
/// </summary>
public sealed class WindowTests : IDisposable
{
    private readonly TempData _data = new();

    public void Dispose() => _data.Dispose();

    [Fact]
    public void TheWindowLoadsAndAnswersKeysAndZoom() => OnUiThread(async () =>
    {
        _data.Add("a", ts: TempData.BaseTs - 24 * 3600, lightDay: "2026-12-01", photo: Pictures.Jpeg(3200, 2400));
        _data.Add("b", photo: Pictures.Jpeg(3200, 2400));
        Ingester.Ingest(_data.Folder);

        // A plain Application with the app's colors. Constructing the real App here would also run its
        // startup, which opens a window on the user's own settings and data folder.
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/GrowCam;component/Theme.xaml", UriKind.Relative),
        });
        var pi = new FolderRemote(Path.Combine(_data.Base, "pi"));
        var services = new AppServices(() => pi, () => new NoRows(), new Answers(), null,
            action => Dispatcher.CurrentDispatcher.BeginInvoke(action));
        var model = new MainViewModel(services, new AppSettings(_data.Root, Path.Combine(_data.Base, "none.md")));
        model.Open();
        var window = new MainWindow(model, null)
        {
            Left = -20000,
            Top = -20000,
            ShowInTaskbar = false,
            ShowActivated = false,
        };
        window.Show();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.Equal([window], app.Windows.Cast<Window>()); // nothing else was started

        void Key_(Key key) => window.RaiseEvent(
            new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent,
            });

        // Zooming past what the reduced copy holds brings in the full photo.
        var shown = Find<ZoomableImage>(window).First(z => z.IsVisible);
        await Until(() => shown.Bitmap is not null);
        Assert.Equal(1600, shown.Bitmap!.PixelWidth);
        shown.ZoomBy(8, new Point(100, 100));
        await Until(() => shown.Bitmap!.PixelWidth == 3200);

        Key_(Key.H);
        Assert.Equal(1, model.Index);
        foreach (var key in new[] { Key.G, Key.G, Key.OemQuestion, Key.I, Key.Y, Key.Escape, Key.N, Key.Escape })
        {
            Key_(key);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }
        await Until(() => !model.Sync.IsBusy && !model.Context.IsLoading);

        model.Filter = Core.Labeling.PhotoFilter.Everything;
        model.CompareCommand.Execute(model.Comparisons.FirstOrDefault()
                                     ?? new CompareItem("earlier", model.Photos[0]));
        var earlier = (ZoomableImage)window.FindName("Earlier");
        var latest = (ZoomableImage)window.FindName("Latest");
        await Until(() => earlier.Bitmap is not null && latest.Bitmap is not null);
        earlier.ZoomBy(3, new Point(50, 50));
        Assert.Equal(earlier.Framing!.Value.Zoom, latest.Framing!.Value.Zoom, 6);
        Key_(Key.Escape);
        Assert.False(model.IsComparing);

        var settings = new SettingsWindow(new SettingsViewModel(model.Settings, null))
        {
            Left = -20000,
            Top = -20000,
            WindowStartupLocation = WindowStartupLocation.Manual,
            ShowActivated = false,
        };
        settings.Show();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        settings.Close();
        window.Close();
    });

    private static async Task Until(Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!done())
        {
            Assert.True(DateTime.UtcNow < deadline, "the window did not get there in time");
            await Task.Delay(50);
        }
    }

    private static IEnumerable<T> Find<T>(DependencyObject from) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            if (child is T found)
            {
                yield return found;
            }
            foreach (var deeper in Find<T>(child))
            {
                yield return deeper;
            }
        }
    }

    // WPF needs a single-threaded apartment with a running dispatcher.
    private static void OnUiThread(Func<Task> test)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.UnhandledException += (_, e) =>
            {
                failure = ExceptionDispatchInfo.Capture(e.Exception);
                e.Handled = true;
                dispatcher.InvokeShutdown();
            };
            dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    await test();
                }
                catch (Exception error)
                {
                    failure = ExceptionDispatchInfo.Capture(error);
                }
                dispatcher.InvokeShutdown();
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(2)), "the window test did not finish");
        failure?.Throw();
    }
}
