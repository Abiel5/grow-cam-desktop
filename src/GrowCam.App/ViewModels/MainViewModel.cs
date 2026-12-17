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
    Areas,
    Trends,
}

public enum SidePanel
{
    None,
    Guide,
    Context,
    Sync,
    Trends,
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
    [NotifyPropertyChangedFor(nameof(Current), nameof(HasPhoto), nameof(PositionText), nameof(HeaderTitle))]
    private int _index;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Current), nameof(HasPhoto), nameof(PositionText), nameof(EmptyText), nameof(GridRows), nameof(HeaderTitle))]
    private IReadOnlyList<PhotoItem> _photos = [];

    [ObservableProperty]
    private int _left;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    private int _done;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyText), nameof(HeaderTitle))]
    private PhotoFilter _filter = PhotoFilter.NeedsLabel;

    [ObservableProperty]
    private DayOption? _selectedDay;

    [ObservableProperty]
    private IReadOnlyList<CompareItem> _comparisons = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsComparing))]
    private CompareItem? _comparing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderTitle))]
    private bool _isGrid;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GridRows))]
    private int _gridColumns = 5;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPanelOpen), nameof(IsGuideOpen), nameof(IsContextOpen), nameof(IsSyncOpen), nameof(IsTrendsOpen))]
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
        Trends = new TrendsViewModel(() => _folder);
        Trends.Measured += OnMeasured;
        Sync.Synced += () => Attempt(() => Reload(Current?.PhotoId));
        CreateOptions();
    }

    public AppSettings Settings { get; private set; }
    public SyncViewModel Sync { get; }
    public ContextViewModel Context { get; }

    public ObservableCollection<DayOption> Days { get; } = [];

    public PhotoItem? Current => Index >= 0 && Index < Photos.Count ? Photos[Index] : null;
    public bool HasPhoto => Current is not null;
    public string HeaderTitle => !IsGrid ? Current?.When ?? ""
        : $"{(Filter == PhotoFilter.Labeled ? "Labeled, newest first:" : "Day grid,")} {Photos.Count} photo{(Photos.Count == 1 ? "" : "s")}";
    public string PositionText => Current is null ? "" : $"{Index + 1} of {Photos.Count}";
    public string EmptyText => Photos.Count > 0 ? ""
        : Filter == PhotoFilter.NeedsLabel && Done > 0 ? "All caught up. Press Labeled on the left to look back."
        : Filter == PhotoFilter.Labeled ? "Nothing labeled yet."
        : "Nothing to show here. Press Y to get new photos from the camera.";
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
        IsEditingAreas = false;
        ForgetNote();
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
        CommitNote();
        var selected = Photos.Where(p => p.IsSelected).Select(p => p.PhotoId).ToHashSet(StringComparer.Ordinal);
        LoadDays();
        var list = _labeling.Photos(Filter, Day);
        (Left, Done) = (list.Left, list.Done);
        Photos = InOrder(list.Photos.Select(view => new PhotoItem(view, _files)
            { IsSelected = selected.Contains(view.PhotoId) }));
        _anchor = null;
        var found = keep is null ? -1 : Photos.ToList().FindIndex(p => p.PhotoId == keep);
        Index = Math.Max(0, found);
        Show(Current);
    }

    // Finished photos are looked back through from the newest; the rest are worked through from the oldest.
    private IReadOnlyList<PhotoItem> InOrder(IEnumerable<PhotoItem> photos) => Filter == PhotoFilter.Labeled
        ? [.. photos.OrderByDescending(p => p.View.Ts)]
        : [.. photos.OrderBy(p => p.View.Ts)];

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
        _newAreaSet = false;
        IsEditingNote = false;
        Comparing = null;
        RefreshPanel();
        RefreshPlants();
        Comparisons = photo is null || _labeling is null || _files is null
            ? []
            : [.. _labeling.Compare(photo.PhotoId, Settings.Comparisons).Select(c => new CompareItem(
                $"{AppSettings.Describe(c.DaysBack)} earlier", new PhotoItem(c.Photo, _files)))];
        if (IsContextOpen)
        {
            _ = Context.LoadAsync(photo?.View.LightDay);
        }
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
                case AppKey.Healthy: KeyHealth(LabelText.Healthy, advance: true); break;
                case AppKey.Unsure: KeyHealth(LabelText.Unsure, advance: true); break;
                case AppKey.Stressed: KeyHealth(LabelText.Stressed, advance: false); break;
                case >= AppKey.Type1 and <= AppKey.Type5: KeyCause(LabelText.StressTypes[key - AppKey.Type1]); break;
                case AppKey.Bad: KeyBad(); break;
                case AppKey.OldDamage: ToggleOldDamage(OldDamageOption.State); break;
                case AppKey.Note: EditNote(); break;
                case AppKey.Undo: Undo(); break;
                case AppKey.LabelDay: LabelDay(); break;
                case AppKey.Context: ToggleContext(); break;
                case AppKey.Grid: ToggleGrid(); break;
                case AppKey.Guide: ToggleGuide(); break;
                case AppKey.Sync: OpenSync(); break;
                case AppKey.Areas: ToggleAreas(); break;
                case AppKey.Trends: ToggleTrends(); break;
            }
        });
    }

    // Escape closes whatever lies on top.
    private void Close()
    {
        if (IsEditingNote)
        {
            NoteText = _noteShown; // what was typed is dropped
            IsEditingNote = false;
        }
        else if (Comparing is not null)
        {
            Comparing = null;
        }
        else if (IsEditingAreas)
        {
            IsEditingAreas = false;
        }
        else if (IsPanelOpen)
        {
            if (!(IsSyncOpen && Sync.IsBusy))
            {
                Panel = SidePanel.None;
            }
        }
        else if (IsGrid)
        {
            ClearSelection();
        }
        else if (Filter == PhotoFilter.Labeled)
        {
            Attempt(ToggleGrid); // a photo opened from the grid goes back to it
        }
    }

    private void ToggleGrid()
    {
        CommitNote();
        Sweep();
        Comparing = null;
        IsEditingAreas = false;
        IsGrid = !IsGrid;
        Show(Current);
    }

    [RelayCommand]
    private void Compare(CompareItem item) => Comparing = item;

    /// <summary>The two bucket buttons. The finished photos come up as a grid.</summary>
    [RelayCommand]
    private void Show(PhotoFilter filter) => Attempt(() =>
    {
        CommitNote();
        var from = Filter;
        if (from != filter)
        {
            foreach (var photo in Photos)
            {
                photo.IsSelected = false; // a selection does not carry over to the other bucket
            }
            _anchor = null;
            Filter = filter;
        }
        var grid = filter == PhotoFilter.Labeled || (from != PhotoFilter.Labeled && IsGrid);
        if (IsGrid != grid)
        {
            ToggleGrid();
        }
    });

    [RelayCommand]
    private void Next() => Attempt(() =>
    {
        if (IsGrid)
        {
            return;
        }
        CommitNote();
        var leaving = Current;
        Sweep();
        if (leaving is not null && !Photos.Contains(leaving))
        {
            Show(Current); // the next photo has moved into its place
        }
        else if (Index < Photos.Count - 1)
        {
            MoveTo(Index + 1);
        }
        else
        {
            Say("last photo in this list");
        }
    });

    [RelayCommand]
    private void Previous() => Attempt(() =>
    {
        if (IsGrid)
        {
            return;
        }
        CommitNote();
        var leaving = Current;
        Sweep();
        if (Index > 0)
        {
            MoveTo(Index - 1);
        }
        else if (leaving is not null && !Photos.Contains(leaving))
        {
            Show(Current);
        }
    });

    private void MoveTo(int index)
    {
        CommitNote();
        Index = index;
        Show(Current);
    }

    // Whether a photo with these labels is still part of the list being shown.
    private bool Belongs(PhotoView view) => Filter switch
    {
        PhotoFilter.NeedsLabel => view.Health is null && !view.IsBad,
        PhotoFilter.LikelyDark => view.Health is null && !view.IsBad && view.IsDark,
        PhotoFilter.Labeled => view.Health is not null || view.IsBad,
        _ => true,
    };

    // Takes out of the list what no longer belongs there. The position stays, so the photo after
    // a removed one comes into view.
    private int Sweep()
    {
        var staying = Photos.Where(p => Belongs(p.View)).ToList();
        var gone = Photos.Count - staying.Count;
        if (gone > 0)
        {
            var index = Photos.Take(Index).Count(p => Belongs(p.View));
            Photos = staying;
            Index = Math.Clamp(index, 0, Math.Max(0, staying.Count - 1));
        }
        return gone;
    }

    // After a label that finishes a photo: it moves to its bucket at once.
    private bool Leave()
    {
        var bucket = Filter == PhotoFilter.Labeled ? "To label" : "Labeled";
        var gone = Sweep();
        if (gone == 0)
        {
            return false;
        }
        Show(Current);
        Say(gone == 1 ? $"moved to {bucket}" : $"{gone} photos moved to {bucket}", 2);
        return true;
    }

    private void RefreshCounts()
    {
        (Left, Done) = _labeling!.Counts(Day);
        LoadDays();
    }

    [RelayCommand]
    private void Undo() => Attempt(() =>
    {
        CommitNote();
        var touched = _labeling!.Undo();
        Say("undone");

        // Photos that had moved to a bucket come back into view, wherever their label now puts them.
        var listed = Photos.Select(p => p.PhotoId).ToHashSet(StringComparer.Ordinal);
        var back = touched.Where(id => !listed.Contains(id))
            .Select(id => _labeling.Photo(id))
            .Where(view => Day is null || view.LightDay == Day)
            .Select(view => new PhotoItem(view, _files!))
            .ToList();
        if (back.Count > 0)
        {
            Photos = InOrder(Photos.Concat(back));
        }
        Refresh(touched);
        if (IsGrid)
        {
            foreach (var photo in Photos)
            {
                photo.IsSelected = touched.Contains(photo.PhotoId);
            }
        }
        else if (Photos.ToList().FindIndex(p => p.PhotoId == touched[0]) is var found and >= 0)
        {
            Index = found;
        }
        Show(Current);
    });

    /// <summary>A box was drawn on the photo on screen.</summary>
    public void DrawBox(BoxArea area, bool oldDamage) => Attempt(() =>
    {
        if (IsGrid || Current is not { } photo || _labeling is null)
        {
            return;
        }
        CommitNote();
        var newlyStressed = !oldDamage && photo.View.Health != LabelText.Stressed;
        _labeling.AddBox(photo.PhotoId, oldDamage ? BoxKind.OldDamage : BoxKind.Stressed, area);
        Refresh([photo.PhotoId]);
        RefreshPanel();
        if (oldDamage)
        {
            Say("boxed as old damage");
            return;
        }
        _lastHealth = LabelText.Stressed;
        _pendingStress = true; // a cause can follow, as after the S key
        Say(newlyStressed
            ? "boxed, photo marked stressed. Box more, 1-5 for a cause, or → to move on"
            : "boxed", 4);
    });

    /// <summary>Takes a box off the photo on screen.</summary>
    public void RemoveBox(PhotoBox box) => Attempt(() =>
    {
        if (IsGrid || Current is not { } photo || _labeling is null || box.PhotoId != photo.PhotoId)
        {
            return;
        }
        CommitNote();
        _labeling.RemoveBox(photo.PhotoId, box.Id);
        Refresh([photo.PhotoId]);
        RefreshPanel();
        Say("box removed; Undo brings it back");
    });

    [RelayCommand]
    private void ApplyDay() => Attempt(LabelDay);

    // The rest of a light day gets the label of this photo, or the last one chosen.
    private void LabelDay()
    {
        if (IsGrid || Current is not { } photo)
        {
            return;
        }
        CommitNote();
        var health = photo.View.Health ?? _lastHealth;
        if (health is null)
        {
            Say("choose healthy, stressed or unsure first, then apply it to the rest of the day", 5);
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
                $"Label {count} unlabeled photo(s) from light day {day} as \"{health}\"?\n"
                + "Single labels are not changed; bad photos and likely-dark photos are skipped."))
        {
            return;
        }
        var labeled = _labeling.LabelDay(day, health, count);
        Say($"labeled {labeled} photo(s) as {health}; Undo takes it back", 5);
        Reload(photo.PhotoId); // the labeled ones drop out of the list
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
