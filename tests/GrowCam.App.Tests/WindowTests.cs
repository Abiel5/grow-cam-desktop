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

        var first = model.Current!.PhotoId;
        Key_(Key.H);
        Assert.NotEqual(first, model.Current!.PhotoId); // labeled, so it left the list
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

        // Enter in the note box saves and gives the keyboard back, so the next key is a command again.
        var note = (System.Windows.Controls.TextBox)window.FindName("NoteBox");
        Keyboard.Focus(note);
        Assert.True(model.IsEditingNote);
        note.Text = "from the window";
        note.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.Enter)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        });
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.Equal((false, false), (model.IsEditingNote, note.IsKeyboardFocused));
        Assert.Equal("from the window", model.Current!.View.Note);

        Key_(Key.N);
        await Until(() => note.IsKeyboardFocused);
        note.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.Escape)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        });
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.Equal((false, false), (model.IsEditingNote, note.IsKeyboardFocused));

        // A real click on a box: the screen must end up showing what was saved.
        var box = Find<System.Windows.Controls.CheckBox>(window)
            .First(c => c.IsVisible && c.DataContext is OptionItem { Value: "healthy" });
        Assert.True(box.IsChecked); // the H key above labeled this photo
        Click(box);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.False(box.IsChecked);
        Assert.Null(model.Current!.View.Health);
        Click(box);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.True(box.IsChecked);
        Assert.Equal("healthy", model.Current.View.Health);

        // Selecting in the grid.
        Key_(Key.G);
        model.SelectAllCommand.Execute(null);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.Equal(model.Photos.Count, model.SelectedCount);
        Key_(Key.G);

        // Drawing a box on the photo, seeing its outline, and removing it with a click.
        model.Filter = Core.Labeling.PhotoFilter.Everything;
        var main = (ZoomableImage)window.FindName("MainPhoto");
        await Until(() => main.Bitmap is not null);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var middle = new Point(main.ActualWidth / 2, main.ActualHeight / 2);
        Assert.True(main.BeginBox(middle, oldDamage: false));
        main.DragBox(new Point(middle.X + 40, middle.Y + 30));
        main.EndBox();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var drawn = Assert.Single(model.Current!.View.Boxes);
        Assert.InRange(drawn.Area.X + drawn.Area.Width, 1, 3200); // photo pixels, inside the photo
        var outline = Assert.Single(main.Outlines);
        // A box is stored in whole photo pixels, so the outline can differ by part of one.
        Assert.Equal(40, outline.Width, 1.0);
        Assert.Equal(30, outline.Height, 1.0);

        // Zooming keeps the outline on the same part of the photo.
        main.ZoomBy(2, middle);
        Assert.InRange(Assert.Single(main.Outlines).Width, 79, 82);

        var inside = new Point(middle.X + 10, middle.Y + 10);
        Assert.True(main.BeginBox(inside, oldDamage: false));
        main.EndBox();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.Empty(model.Current.View.Boxes);
        Assert.Empty(main.Outlines);

        // In area mode the same drag draws a plant area, shown with its name, and the trends panel opens.
        Key_(Key.P);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.True(main.BeginBox(middle, oldDamage: false));
        main.DragBox(new Point(middle.X + 60, middle.Y + 40));
        main.EndBox();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.Equal("Plant 1", Assert.Single(model.Areas).Name);
        Assert.Equal(3, Assert.Single(main.Outlines).StrokeThickness);
        Assert.Empty(model.Current.View.Boxes);
        await Until(() => !model.Trends.IsMeasuring);
        Key_(Key.T);
        await Until(() => !model.Trends.IsLoading && model.Trends.Plants.Count == 1);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var chart = Find<TrendChart>(window).First(c => c.IsVisible);
        Assert.Equal(model.Trends.Plants[0].Days.Count, chart.Points.Count);
        Assert.NotEmpty(chart.Points);
        Key_(Key.Escape); // leaves area mode
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.False(model.IsEditingAreas);
        Assert.Empty(main.Outlines); // the boxes are shown again, and there are none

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

    private static void Click(System.Windows.Controls.Primitives.ToggleButton box) =>
        typeof(System.Windows.Controls.Primitives.ToggleButton)
            .GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(box, null);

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
