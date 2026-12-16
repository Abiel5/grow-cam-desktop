using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GrowCam.App.ViewModels;
using GrowCam.App.Views;

namespace GrowCam.App;

/// <summary>
/// Renders the main window to a PNG with nobody present:
/// <c>GrowCam.exe --screenshot out.png [--view main|grid|labeled|guide|context|sync|compare|areas|trends]
/// [--index N] [--select N]</c>.
/// </summary>
internal static class Screenshot
{
    public static async Task TakeAsync(MainWindow window, MainViewModel model, string file, string view, int index,
        int select)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = window.Top = -20000; // off every screen
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        window.Show();

        for (var i = 0; i < index; i++)
        {
            model.HandleKey(AppKey.Next);
        }
        switch (view)
        {
            case "grid": model.HandleKey(AppKey.Grid); break;
            case "labeled": model.ShowCommand.Execute(Core.Labeling.PhotoFilter.Labeled); break;
            case "guide": model.HandleKey(AppKey.Guide); break;
            case "context": model.HandleKey(AppKey.Context); break;
            case "sync": model.HandleKey(AppKey.Sync); break;
            case "compare" when model.Comparisons.Count > 0: model.CompareCommand.Execute(model.Comparisons[0]); break;
            case "areas": model.HandleKey(AppKey.Areas); break;
            case "trends": model.HandleKey(AppKey.Trends); break;
            case "main": break;
            default: throw new ArgumentException($"there is nothing to show for --view {view}");
        }
        foreach (var photo in model.Photos.Take(select).ToList())
        {
            model.ToggleSelect(photo);
        }
        model.Toast = null;

        await Settle(model);

        var content = (FrameworkElement)window.Content;
        var bitmap = new RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96,
            PixelFormats.Pbgra32);
        bitmap.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(file);
        encoder.Save(output);
    }

    // Waits until pictures and panels have finished loading and been laid out.
    private static async Task Settle(MainViewModel model)
    {
        var deadline = DateTime.UtcNow.AddMinutes(1);
        var quiet = 0;
        while (quiet < 3 && DateTime.UtcNow < deadline)
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            await Task.Delay(150);
            var busy = PhotoImages.Pending > 0 || model.Sync.IsBusy || model.Context.IsLoading
                       || model.Trends.IsLoading || model.Trends.IsMeasuring;
            quiet = busy ? 0 : quiet + 1;
        }
    }
}
