using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using GrowCam.Core.Context;
using GrowCam.Core.Settings;

namespace GrowCam.App.ViewModels;

/// <summary>Sensors, doses and events around the current photo's light day.</summary>
public sealed partial class ContextViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly Func<DataFolder?> _folder;
    private int _latest;
    private string? _shown;

    [ObservableProperty]
    private string _title = "Context";

    [ObservableProperty]
    private string _text = "";

    [ObservableProperty]
    private bool _isLoading;

    public ContextViewModel(AppServices services, Func<DataFolder?> folder)
    {
        _services = services;
        _folder = folder;
    }

    public async Task LoadAsync(string? day)
    {
        if (day is null || _folder() is not { } folder)
        {
            _shown = null;
            Text = "no photo";
            return;
        }
        if (day == _shown)
        {
            return;
        }
        var ticket = ++_latest;
        _shown = day;
        Title = $"Context for light day {day}";
        Text = "reading the hydroponics Pi...";
        IsLoading = true;
        try
        {
            var data = await Task.Run(() =>
                new ContextService(folder, _services.RemoteQuery()).Get(ContextService.ParseDay(day)));
            if (ticket == _latest) // the user may have moved to another day meanwhile
            {
                Text = Format(data);
            }
        }
        catch (Exception error)
        {
            if (ticket == _latest)
            {
                Text = error.Message;
                _shown = null; // so that it is tried again
            }
        }
        finally
        {
            if (ticket == _latest)
            {
                IsLoading = false;
            }
        }
    }

    public static string Format(ContextData data)
    {
        var text = new StringBuilder();
        static string Time(double ts) => DateTimeOffset.FromUnixTimeSeconds((long)ts).ToLocalTime()
            .ToString("h:mm tt", CultureInfo.CurrentCulture);
        static string Number(double? value, string format) =>
            value?.ToString(format, CultureInfo.InvariantCulture) ?? "-";

        // Doses and events are short and come first; the sensor table is long.
        text.AppendLine("Doses");
        if (data.Doses.Count == 0)
        {
            text.AppendLine("  none");
        }
        foreach (var d in data.Doses)
        {
            text.AppendLine(
                $"  {Time(d.Ts),-9}{d.PumpId,-8}{Number(d.VolumeMl, "0.0"),7} mL  {d.GrowStage}".TrimEnd());
        }

        text.AppendLine().AppendLine("Events");
        if (data.Events is null)
        {
            text.AppendLine("  grow records not set up yet");
        }
        else if (data.Events.Count == 0)
        {
            text.AppendLine("  none");
        }
        else
        {
            foreach (var e in data.Events)
            {
                text.AppendLine($"  {PhotoItem.Format(e.Ts)}  {e.Type}  {e.Note}".TrimEnd());
            }
        }

        text.AppendLine().AppendLine("Sensors (30-minute averages)");
        if (data.Sensors.Count == 0)
        {
            text.AppendLine("  none");
        }
        else
        {
            text.AppendLine($"  {"time",-9}{"pH",6}{"EC",7}{"water",7}{"air",7}{"RH",6}");
            foreach (var s in data.Sensors)
            {
                text.AppendLine($"  {Time(s.Ts),-9}{Number(s.Ph, "0.00"),6}{Number(s.Ec, "0"),7}"
                                + $"{Number(s.WaterTempF, "0.0"),7}{Number(s.AirTempF, "0.0"),7}"
                                + $"{Number(s.AirHumidity, "0.0"),6}");
            }
        }
        return text.ToString();
    }
}
