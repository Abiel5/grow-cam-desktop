using System.IO;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GrowCam.Core;
using GrowCam.Core.Data;
using GrowCam.Core.Imaging;
using GrowCam.Core.Labeling;
using GrowCam.Core.Settings;
using Microsoft.Data.Sqlite;

namespace GrowCam.App.ViewModels;

/// <summary>What the keyboard can ask for.</summary>
public enum AppKey
{
    Healthy,
    Stressed,
    Unsure,
    Bad,
    OldDamage,
    Note,
    Next,
    Previous,
    Undo,
    LabelDay,
    Context,
    Grid,
    Guide,
    Sync,
    Type1,
    Type2,
    Type3,
    Type4,
    Type5,
    Escape,
}

public enum SidePanel
{
    None,
    Guide,
    Context,
    Sync,
}

/// <summary>A short message; a new instance each time, so the same words show again.</summary>
public sealed class Toast(string text, int seconds)
{
    public string Text { get; } = text;
    public int Seconds { get; } = seconds;
}

/// <summary>The labeling screen.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly AppServices _services;
    private LabelingService? _labeling;
    private PhotoFiles? _files;
    private DataFolder? _folder;
    private string? _lastHealth;
    private bool _pendingStress;
    private bool _loading; // set while the lists are filled, so the pickers do not reload again

    [ObservableProperty]
    private string? _problem;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Current), nameof(HasPhoto), nameof(PositionText))]
    private int _index;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Current), nameof(HasPhoto), nameof(PositionText), nameof(EmptyText), nameof(GridRows))]
    private IReadOnlyList<PhotoItem> _photos = [];

    [ObservableProperty]
    private int _left;

    [ObservableProperty]
    private PhotoFilter _filter = PhotoFilter.NeedsLabel;

    [ObservableProperty]
    private DayOption? _selectedDay;

    [ObservableProperty]
    private IReadOnlyList<Chip> _chips = [];

    [ObservableProperty]
    private IReadOnlyList<CompareItem> _comparisons = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsComparing))]
    private CompareItem? _comparing;

    [ObservableProperty]
    private bool _isGrid;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GridRows))]
    private int _gridColumns = 5;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPanelOpen), nameof(IsGuideOpen), nameof(IsContextOpen), nameof(IsSyncOpen))]
    private SidePanel _panel;

    [ObservableProperty]
    private IReadOnlyList<GuideBlock> _guideBlocks = [];

    [ObservableProperty]
    private bool _isEditingNote;

    [ObservableProperty]
    private string _noteText = "";

    [ObservableProperty]
    private Toast? _toast;

    public MainViewModel(AppServices services, AppSettings settings)
    {
        _services = services;
        Settings = settings;
        Sync = new SyncViewModel(services, () => _folder);
        Context = new ContextViewModel(services, () => _folder);
        Sync.Synced += () => Attempt(() => Reload(Current?.PhotoId));
    }

    public AppSettings Settings { get; private set; }
    public SyncViewModel Sync { get; }
    public ContextViewModel Context { get; }

    public ObservableCollection<DayOption> Days { get; } = [];

    public PhotoItem? Current => Index >= 0 && Index < Photos.Count ? Photos[Index] : null;
    public bool HasPhoto => Current is not null;
    public string PositionText => Current is null ? "" : $"{Index + 1} of {Photos.Count}";
    public string EmptyText => Photos.Count > 0 ? "" : "Nothing to show here. Press Y to get new photos from the camera.";
    public bool IsComparing => Comparing is not null;
    public bool IsPanelOpen => Panel != SidePanel.None;
    public bool IsGuideOpen => Panel == SidePanel.Guide;
    public bool IsContextOpen => Panel == SidePanel.Context;
    public bool IsSyncOpen => Panel == SidePanel.Sync;

    /// <summary>The list cut into rows, so that the grid only builds what is on screen.</summary>
    public IReadOnlyList<PhotoItem[]> GridRows => [.. Photos.Chunk(Math.Max(1, GridColumns))];

    /// <summary>Opens the data folder. A problem is shown on the screen rather than thrown.</summary>
    public void Open(AppSettings? settings = null)
    {
        Settings = settings ?? Settings;
        _folder = null;
        Photos = [];
        Problem = null;
        try
        {
            var folder = DataFolder.Open(Settings.DataRoot);
            SystemDriveGuard.Check(folder.Root, _services.SystemDrive);
            Dataset.Initialize(folder); // creates what is missing and checks the version
            _folder = folder;
            _files = new PhotoFiles(folder);
            _labeling = new LabelingService(folder);
            _loading = true;
            Filter = PhotoFilter.NeedsLabel;
            SelectedDay = null;
            _loading = false;
            Reload(null);
        }
        catch (Exception error) when (Handled(error))
        {
            Problem = error.Message;
            Show(null);
        }
    }

    partial void OnFilterChanged(PhotoFilter value)
    {
        if (!_loading)
        {
            Attempt(() => Reload(null));
        }
    }

    partial void OnSelectedDayChanged(DayOption? value)
    {
        if (!_loading && value is not null)
        {
            Attempt(() => Reload(null));
        }
    }

    private string? Day => SelectedDay?.Day;

    private void Reload(string? keep)
    {
        if (_labeling is null || _files is null)
        {
            return;
        }
        LoadDays();
        var list = _labeling.Photos(Filter, Day);
        Left = list.Left;
        Photos = [.. list.Photos.Select(view => new PhotoItem(view, _files))];
        var found = keep is null ? -1 : Photos.ToList().FindIndex(p => p.PhotoId == keep);
        Index = Math.Max(0, found);
        Show(Current);
    }

    private void LoadDays()
    {
        var chosen = Day;
        _loading = true;
        try
        {
            Days.Clear();
            Days.Add(new DayOption(null, "all days"));
            foreach (var day in _labeling!.Days())
            {
                Days.Add(new DayOption(day.LightDay, $"{day.LightDay} ({day.Unlabeled} to label)"));
            }
            SelectedDay = Days.FirstOrDefault(d => d.Day == chosen) ?? Days[0];
        }
        finally
        {
            _loading = false;
        }
    }

    private void Show(PhotoItem? photo)
    {
        _pendingStress = false;
        IsEditingNote = false;
        Comparing = null;
        Chips = photo is null ? [] : ChipsFor(photo.View);
        Comparisons = photo is null || _labeling is null || _files is null
            ? []
            : [.. _labeling.Compare(photo.PhotoId).Select(c => new CompareItem(
                $"{c.DaysBack} day{(c.DaysBack > 1 ? "s" : "")} earlier", new PhotoItem(c.Photo, _files)))];
        if (IsContextOpen)
        {
            _ = Context.LoadAsync(photo?.View.LightDay);
        }
    }

    private static IReadOnlyList<Chip> ChipsFor(PhotoView view)
    {
        var chips = new List<Chip>();
        if (view.Health is not null)
        {
            chips.Add(new Chip(view.StressType is null ? view.Health : $"{view.Health} · {view.StressType}", view.Health));
        }
        if (view.OldDamage)
        {
            chips.Add(new Chip("old damage", "none"));
        }
        if (view.IsBad)
        {
            chips.Add(new Chip("bad photo", "bad"));
        }
        if (view.IsDark)
        {
            chips.Add(new Chip("likely dark", "unsure"));
        }
        if (!string.IsNullOrEmpty(view.Note))
        {
            chips.Add(new Chip($"note: {view.Note}", "none"));
        }
        return chips;
    }

    [RelayCommand]
    private void Press(AppKey key) => HandleKey(key);

    public void HandleKey(AppKey key)
    {
        if (key == AppKey.Escape)
        {
            Close();
            return;
        }
        if (Problem is not null || _folder is null)
        {
            return;
        }
        Attempt(() =>
        {
            switch (key)
            {
                case AppKey.Next: Next(); break;
                case AppKey.Previous: Previous(); break;
                case AppKey.Healthy: SetHealth(LabelText.Healthy, advance: true); break;
                case AppKey.Unsure: SetHealth(LabelText.Unsure, advance: true); break;
                case AppKey.Stressed: Stressed(); break;
                case >= AppKey.Type1 and <= AppKey.Type5: SetStressType(LabelText.StressTypes[key - AppKey.Type1]); break;
                case AppKey.Bad: ToggleBad(); break;
                case AppKey.OldDamage: ToggleOldDamage(); break;
                case AppKey.Note: EditNote(); break;
                case AppKey.Undo: Undo(); break;
                case AppKey.LabelDay: LabelDay(); break;
                case AppKey.Context: ToggleContext(); break;
                case AppKey.Grid: IsGrid = !IsGrid; Comparing = null; break;
                case AppKey.Guide: ToggleGuide(); break;
                case AppKey.Sync: OpenSync(); break;
            }
        });
    }

    // Escape closes whatever lies on top.
    private void Close()
    {
        if (IsEditingNote)
        {
            IsEditingNote = false;
        }
        else if (Comparing is not null)
        {
            Comparing = null;
        }
        else if (!(IsSyncOpen && Sync.IsBusy))
        {
            Panel = SidePanel.None;
        }
    }

    [RelayCommand]
    private void Select(PhotoItem photo)
    {
        var found = Photos.ToList().IndexOf(photo);
        if (found >= 0)
        {
            IsGrid = false;
            Index = found;
            Attempt(() => Show(Current));
        }
    }

    [RelayCommand]
    private void Compare(CompareItem item) => Comparing = item;

    private void Next()
    {
        if (Index < Photos.Count - 1)
        {
            Index++;
            Show(Current);
        }
        else
        {
            Say("last photo in this list");
        }
    }

    private void Previous()
    {
        if (Index > 0)
        {
            Index--;
            Show(Current);
        }
    }

    private void Replace(PhotoView view)
    {
        if (Current is { } photo && photo.PhotoId == view.PhotoId)
        {
            photo.View = view;
            Chips = ChipsFor(view);
        }
    }

    private void RefreshCounts()
    {
        var days = _labeling!.Days();
        Left = (int)(Day is null ? days.Sum(d => d.Unlabeled) : days.FirstOrDefault(d => d.LightDay == Day)?.Unlabeled ?? 0);
        LoadDays();
    }

    private void SetHealth(string value, bool advance)
    {
        if (Current is not { } photo)
        {
            return;
        }
        Replace(_labeling!.Label(photo.PhotoId, LabelKind.Health, value));
        _lastHealth = value;
        RefreshCounts();
        if (advance)
        {
            Next();
        }
    }

    // Stressed waits, so that a type can follow.
    private void Stressed()
    {
        if (Current is null)
        {
            return;
        }
        SetHealth(LabelText.Stressed, advance: false);
        _pendingStress = true;
        Say("stressed. 1 nutrient  2 light  3 heat  4 pest  5 other, or → to move on", 4);
    }

    private void SetStressType(string type)
    {
        if (!_pendingStress || Current is not { } photo)
        {
            return;
        }
        Replace(_labeling!.Label(photo.PhotoId, LabelKind.StressType, type));
        _pendingStress = false;
        Next();
    }

    private void ToggleBad()
    {
        if (Current is not { } photo)
        {
            return;
        }
        var view = _labeling!.SetUsable(photo.PhotoId, photo.IsBad ? null : LabelText.Bad);
        Replace(view);
        RefreshCounts();
        if (view.IsBad)
        {
            Next();
        }
    }

    private void ToggleOldDamage()
    {
        if (Current is { } photo)
        {
            Replace(_labeling!.Label(photo.PhotoId, LabelKind.OldDamage,
                photo.View.OldDamage ? LabelText.No : LabelText.Yes));
        }
    }

    private void EditNote()
    {
        if (Current is { } photo)
        {
            NoteText = photo.View.Note ?? "";
            IsEditingNote = true;
        }
    }

    [RelayCommand]
    public void SaveNote()
    {
        var note = NoteText.Trim();
        if (Current is { } photo && note.Length > 0)
        {
            Attempt(() =>
            {
                Replace(_labeling!.Label(photo.PhotoId, LabelKind.Note, note));
                IsEditingNote = false;
            });
        }
    }

    private void Undo()
    {
        var touched = _labeling!.Undo();
        Say("undone");
        Reload(touched.Count > 0 ? touched[0] : null);
    }

    private void LabelDay()
    {
        if (Current is not { } photo)
        {
            return;
        }
        if (_lastHealth is null)
        {
            Say("choose a label first (H, S or U), then press D to apply it to the whole day", 5);
            return;
        }
        var day = photo.View.LightDay;
        var count = _labeling!.BulkCount(day);
        if (count == 0)
        {
            Say("nothing left to label in that light day");
            return;
        }
        if (!_services.Dialogs.Confirm(
                $"Label {count} unlabeled photo(s) from light day {day} as \"{_lastHealth}\"?\n"
                + "Single labels are not changed; bad photos and likely-dark photos are skipped."))
        {
            return;
        }
        var labeled = _labeling.LabelDay(day, _lastHealth, count);
        Say($"labeled {labeled} photo(s) as {_lastHealth}; Z undoes it", 5);
        Reload(photo.PhotoId);
    }

    private void ToggleContext()
    {
        Panel = IsContextOpen ? SidePanel.None : SidePanel.Context;
        if (IsContextOpen)
        {
            _ = Context.LoadAsync(Current?.View.LightDay);
        }
    }

    private void ToggleGuide()
    {
        Panel = IsGuideOpen ? SidePanel.None : SidePanel.Guide;
        if (IsGuideOpen)
        {
            GuideBlocks = Guide.Parse(File.Exists(Settings.GuidePath)
                ? File.ReadAllText(Settings.GuidePath)
                : $"The labeling guide was not found at {Settings.GuidePath}. Its location is set in Settings.");
        }
    }

    private void OpenSync()
    {
        Panel = SidePanel.Sync;
        if (!Sync.IsBusy)
        {
            _ = Sync.CheckAsync();
        }
    }

    private void Say(string text, int seconds = 3) => Toast = new Toast(text, seconds);

    private static bool Handled(Exception error) =>
        error is GrowCamException or IOException or UnauthorizedAccessException or SqliteException;

    private void Attempt(Action action)
    {
        try
        {
            action();
        }
        catch (Exception error) when (Handled(error))
        {
            Say(error.Message, 6);
        }
    }
}
