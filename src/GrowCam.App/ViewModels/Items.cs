using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GrowCam.Core.Imaging;
using GrowCam.Core.Labeling;

namespace GrowCam.App.ViewModels;

/// <summary>A picture to show. A null size means the full photo.</summary>
public sealed record ImageRequest(PhotoFiles Files, string PhotoId, string? File, ViewSize? Size);

/// <summary>
/// One checkbox of the label panel. The state is null when the chosen photos differ.
/// </summary>
public sealed partial class OptionItem : ObservableObject
{
    private readonly Action<bool?> _toggle;

    [ObservableProperty]
    private bool _isEnabled;

    public OptionItem(string text, string key, string value, Action<bool?> toggle)
    {
        Text = text;
        Key = key;
        Value = value;
        _toggle = toggle;
    }

    public string Text { get; }

    /// <summary>The keyboard shortcut, shown beside the words.</summary>
    public string Key { get; }

    /// <summary>The stored word, which also picks the color.</summary>
    public string Value { get; }

    public bool? State { get; private set; } = false;

    [RelayCommand]
    private void Toggle() => _toggle(State);

    internal void Set(bool? state, bool enabled)
    {
        State = state;
        IsEnabled = enabled;
        // Raised even when nothing changed: a click has already flipped the box on screen.
        OnPropertyChanged(nameof(State));
    }
}

public sealed record DayOption(string? Day, string Label);

/// <summary>One photo in the current list.</summary>
public sealed partial class PhotoItem : ObservableObject
{
    private readonly PhotoFiles _files;

    [ObservableProperty]
    private PhotoView _view;

    [ObservableProperty]
    private bool _isSelected;

    public PhotoItem(PhotoView view, PhotoFiles files)
    {
        _view = view;
        _files = files;
        Thumb = new ImageRequest(files, view.PhotoId, view.File, ViewSize.Thumb);
    }

    public string PhotoId => View.PhotoId;

    public ImageRequest Thumb { get; }
    public ImageRequest Large => new(_files, View.PhotoId, View.File, ViewSize.Large);
    public ImageRequest Full => new(_files, View.PhotoId, View.File, null);

    /// <summary>The health label, or "none": it picks the border color.</summary>
    public string State => View.Health ?? "none";

    public bool IsBad => View.IsBad;

    public string When => Format(View.Ts);

    public string Caption => View.IsDark ? When + " · dark" : When;

    public static string Format(double ts) => DateTimeOffset.FromUnixTimeMilliseconds((long)(ts * 1000))
        .ToLocalTime().ToString("ddd, MMM d, h:mm tt", CultureInfo.CurrentCulture);

    partial void OnViewChanged(PhotoView value)
    {
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(IsBad));
        OnPropertyChanged(nameof(Caption));
    }
}

public sealed record CompareItem(string Label, PhotoItem Photo);
