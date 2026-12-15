using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GrowCam.Core.Data;
using GrowCam.Core.Labeling;

namespace GrowCam.App.ViewModels;

/// <summary>
/// The label panel. Its boxes show the labels of the targets: the photo on screen, or in the day
/// grid the selected photos. Ticking a box changes all of them as one step.
/// </summary>
public sealed partial class MainViewModel
{
    private PhotoItem? _anchor; // where a shift-click selection starts
    private IReadOnlyList<string> _noteTargets = []; // the photos the note box is showing
    private string _noteShown = "";

    [ObservableProperty]
    private string _panelTitle = "";

    [ObservableProperty]
    private string _panelHint = "";

    [ObservableProperty]
    private bool _hasTargets;

    public IReadOnlyList<OptionItem> HealthOptions { get; private set; } = [];
    public IReadOnlyList<OptionItem> CauseOptions { get; private set; } = [];
    public OptionItem OldDamageOption { get; private set; } = null!;
    public OptionItem BadOption { get; private set; } = null!;

    public int SelectedCount => Photos.Count(p => p.IsSelected);

    private IReadOnlyList<PhotoItem> Targets =>
        IsGrid ? [.. Photos.Where(p => p.IsSelected)] : Current is { } photo ? [photo] : [];

    private void CreateOptions()
    {
        HealthOptions =
        [
            Option("Healthy", "H", LabelText.Healthy, TickHealth),
            Option("Stressed", "S", LabelText.Stressed, TickHealth),
            Option("Unsure", "U", LabelText.Unsure, TickHealth),
        ];
        CauseOptions =
        [
            .. LabelText.StressTypes.Select((type, i) => Option(
                char.ToUpperInvariant(type[0]) + type[1..], $"{i + 1}", type, TickCause)),
        ];
        OldDamageOption = Option("Old damage", "O", "old_damage", (_, state) => ToggleOldDamage(state));
        BadOption = Option("Bad photo", "B", LabelText.Bad, (_, state) => TickBad(state));
    }

    // Healthy and unsure finish a photo. Stressed waits, so that a cause can be given.
    private void TickHealth(string value, bool? state)
    {
        if (state == true)
        {
            SetHealth(null);
        }
        else if (SetHealth(value) && value != LabelText.Stressed)
        {
            Leave();
        }
    }

    private void TickCause(string type, bool? state)
    {
        SetCause(state == true ? null : type);
        if (state != true)
        {
            Leave();
        }
    }

    private void TickBad(bool? state)
    {
        ToggleBad(state);
        if (state != true)
        {
            Leave();
        }
    }

    private OptionItem Option(string text, string key, string value, Action<string, bool?> toggle) =>
        new(text, key, value, state => Attempt(() =>
        {
            CommitNote();
            toggle(value, state);
            RefreshPanel();
        }));

    partial void OnIsGridChanged(bool value) => RefreshPanel();

    /// <summary>Fills the boxes and the note from the targets.</summary>
    private void RefreshPanel()
    {
        CommitNote();
        var targets = Targets;
        var count = targets.Count;
        HasTargets = count > 0;
        PanelTitle = !IsGrid ? "Label this photo"
            : count == 0 ? "No photos selected"
            : $"Label {count} selected photo{(count == 1 ? "" : "s")}";
        // A stressed photo stays put until a cause is given or the user moves on.
        var waiting = targets.Any(p => !Belongs(p.View));
        PanelHint = IsGrid
            ? waiting ? "Tick a cause, or press Done to move these on."
                : "Click to select, shift-click for a range, double-click to open."
            : waiting ? "Tick a cause, or press Next to move on."
            : Current?.View.IsDark == true ? "This photo looks dark: the lights may have been off."
            : Filter == PhotoFilter.Labeled ? "Esc goes back to the grid." : "";

        foreach (var option in HealthOptions)
        {
            option.Set(All(targets, p => p.View.Health == option.Value), count > 0);
        }
        var stressed = targets.Where(p => p.View.Health == LabelText.Stressed).ToList();
        foreach (var option in CauseOptions)
        {
            option.Set(All(stressed, p => p.View.StressType == option.Value), stressed.Count > 0);
        }
        OldDamageOption.Set(All(targets, p => p.View.OldDamage), count > 0);
        BadOption.Set(All(targets, p => p.IsBad), count > 0);

        var notes = targets.Select(p => p.View.Note ?? "").Distinct().ToList();
        _noteTargets = [.. targets.Select(p => p.PhotoId)];
        _noteShown = notes.Count == 1 ? notes[0] : "";
        NoteText = _noteShown;
        if (notes.Count > 1)
        {
            PanelHint = "These photos have different notes. Typing one replaces them.";
        }
        OnPropertyChanged(nameof(SelectedCount));
    }

    private static bool? All(IReadOnlyList<PhotoItem> targets, Func<PhotoItem, bool> matches)
    {
        var found = targets.Count(matches);
        return found == 0 ? false : found == targets.Count ? true : null;
    }

    // Brings the changed photos up to date on screen, without reading the whole list again.
    private void Refresh(IReadOnlyList<string> changed)
    {
        if (changed.Count == 0)
        {
            return;
        }
        var ids = changed.ToHashSet(StringComparer.Ordinal);
        foreach (var photo in Photos.Where(p => ids.Contains(p.PhotoId)))
        {
            photo.View = _labeling!.Photo(photo.PhotoId);
        }
        RefreshCounts();
    }

    /// <summary>Returns false when there was nothing to label or the user said no.</summary>
    private bool SetHealth(string? value)
    {
        var targets = Targets;
        if (targets.Count == 0)
        {
            return false;
        }
        var different = targets.Count(p => p.View.Health is not null && p.View.Health != value);
        if (value is not null && targets.Count > 1 && different > 0 && !_services.Dialogs.Confirm(
                $"{different} of the {targets.Count} selected photos already have a different health label. "
                + $"Change them to \"{value}\" too?"))
        {
            return false;
        }
        Refresh(_labeling!.Apply([.. targets.Select(p => p.PhotoId)], LabelKind.Health, value));
        _lastHealth = value ?? _lastHealth;
        return true;
    }

    // A cause belongs to stressed photos only.
    private void SetCause(string? type)
    {
        var stressed = Targets.Where(p => p.View.Health == LabelText.Stressed).Select(p => p.PhotoId).ToList();
        if (stressed.Count > 0)
        {
            Refresh(_labeling!.Apply(stressed, LabelKind.StressType, type));
        }
    }

    private void ToggleOldDamage(bool? state)
    {
        var ids = Targets.Select(p => p.PhotoId).ToList();
        if (ids.Count > 0)
        {
            Refresh(_labeling!.Apply(ids, LabelKind.OldDamage, state == true ? LabelText.No : LabelText.Yes));
            RefreshPanel();
        }
    }

    private void ToggleBad(bool? state)
    {
        var ids = Targets.Select(p => p.PhotoId).ToList();
        if (ids.Count > 0)
        {
            Refresh(_labeling!.SetUsable(ids, state == true ? null : LabelText.Bad));
            RefreshPanel();
        }
    }

    // Keys set a label rather than toggle it, and on a single photo move on.
    private void KeyHealth(string value, bool advance)
    {
        CommitNote();
        if (!SetHealth(value))
        {
            if (IsGrid && SelectedCount == 0)
            {
                Say("select photos first");
            }
            return;
        }
        RefreshPanel();
        if (value == LabelText.Stressed)
        {
            _pendingStress = true; // waits, so that a cause can follow
            Say("stressed. 1 nutrient  2 light  3 heat  4 pest  5 other, or → to move on", 4);
        }
        else if (advance && !Leave())
        {
            Next();
        }
    }

    private void KeyCause(string type)
    {
        if (IsGrid)
        {
            SetCause(type);
            RefreshPanel();
            Leave();
        }
        else if (_pendingStress)
        {
            SetCause(type);
            _pendingStress = false;
            RefreshPanel();
            if (!Leave())
            {
                Next();
            }
        }
    }

    private void KeyBad()
    {
        var marking = BadOption.State != true;
        ToggleBad(BadOption.State);
        if (marking && !Leave())
        {
            Next();
        }
    }

    private void EditNote()
    {
        if (Targets.Count > 0)
        {
            IsEditingNote = true;
        }
    }

    /// <summary>Saves what is in the note box, if it was changed. Emptying it removes the note.</summary>
    public void CommitNote()
    {
        var note = NoteText.Trim();
        if (_labeling is null || _noteTargets.Count == 0 || note == _noteShown)
        {
            return;
        }
        _noteShown = note; // first, so that refreshing cannot save it twice
        Attempt(() => Refresh(_labeling.Apply(_noteTargets, LabelKind.Note, note.Length > 0 ? note : null)));
    }

    /// <summary>Enter in the note box.</summary>
    [RelayCommand]
    public void SaveNote()
    {
        CommitNote();
        IsEditingNote = false;
        RefreshPanel();
    }

    private void ForgetNote()
    {
        _noteTargets = [];
        _noteShown = "";
        NoteText = "";
    }

    public void ToggleSelect(PhotoItem photo)
    {
        CommitNote();
        Sweep(); // starting on another photo finishes the ones already labeled
        if (!Photos.Contains(photo))
        {
            RefreshPanel();
            return;
        }
        photo.IsSelected = !photo.IsSelected;
        _anchor = photo;
        RefreshPanel();
    }

    /// <summary>Selects everything from the last clicked photo to this one.</summary>
    public void SelectRange(PhotoItem photo)
    {
        var list = Photos.ToList();
        var from = _anchor is null ? -1 : list.IndexOf(_anchor);
        var to = list.IndexOf(photo);
        if (from < 0 || to < 0)
        {
            ToggleSelect(photo);
            return;
        }
        CommitNote();
        for (var i = Math.Min(from, to); i <= Math.Max(from, to); i++)
        {
            list[i].IsSelected = true;
        }
        RefreshPanel();
    }

    [RelayCommand]
    private void SelectAll()
    {
        CommitNote();
        foreach (var photo in Photos)
        {
            photo.IsSelected = true;
        }
        RefreshPanel();
    }

    [RelayCommand]
    private void ClearSelection()
    {
        CommitNote();
        foreach (var photo in Photos)
        {
            photo.IsSelected = false;
        }
        _anchor = null;
        Sweep();
        Show(Current);
    }

    /// <summary>Shows one photo from the grid.</summary>
    public void OpenPhoto(PhotoItem photo)
    {
        var found = Photos.ToList().IndexOf(photo);
        if (found >= 0)
        {
            CommitNote();
            IsGrid = false;
            Attempt(() => MoveTo(found));
        }
    }
}
