using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GrowCam.Core.Data;
using GrowCam.Core.Labeling;
using GrowCam.Core.Measuring;

namespace GrowCam.App.ViewModels;

/// <summary>Plant areas on the photo, the plants' numbers and the trends panel.</summary>
public sealed partial class MainViewModel
{
    private bool _newAreaSet;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PhotoHint))]
    private bool _isEditingAreas;

    [ObservableProperty]
    private IReadOnlyList<PlantArea> _areas = [];

    [ObservableProperty]
    private IReadOnlyList<PlantLine> _plantLines = [];

    public TrendsViewModel Trends { get; }

    public bool IsTrendsOpen => Panel == SidePanel.Trends;

    /// <summary>The line under the photo: how to use the mouse.</summary>
    public string PhotoHint => IsEditingAreas
        ? "Plant areas: right-drag or Shift-drag a box around each plant · right-click an area to remove it · P or Esc when done"
        : "Scroll to zoom · drag to move · double-click for full size · ← → previous and next\n"
          + "Right-drag or Shift-drag to box stress · add Ctrl for old damage · right-click a box to remove it";

    private void ToggleAreas()
    {
        if (!IsEditingAreas && (IsGrid || Current is null))
        {
            Say("open a photo first: plant areas are drawn on one photo");
            return;
        }
        IsEditingAreas = !IsEditingAreas;
        _newAreaSet = false;
        if (IsEditingAreas)
        {
            Say(Areas.Count == 0
                ? "drag a box around each plant; it applies to this photo and the ones after it"
                : "these areas apply to this photo; draw more, or right-click one to remove it", 5);
        }
    }

    private void ToggleTrends()
    {
        Panel = IsTrendsOpen ? SidePanel.None : SidePanel.Trends;
        if (IsTrendsOpen)
        {
            _ = Trends.LoadAsync();
        }
    }

    /// <summary>A plant area was drawn on the photo on screen.</summary>
    public void DrawArea(BoxArea area) => Attempt(() =>
    {
        if (!IsEditingAreas || IsGrid || Current is not { } photo || _folder is null)
        {
            return;
        }
        var added = PlantAreas.Add(_folder, photo.PhotoId, area, _newAreaSet);
        _newAreaSet = false;
        RefreshPlants();
        Say($"{added.Name} added; measuring the photos it applies to", 4);
        _ = Trends.MeasureAsync();
    });

    /// <summary>Removes a plant area and its measurements.</summary>
    public void RemoveArea(PlantArea area) => Attempt(() =>
    {
        if (!IsEditingAreas || _folder is null || !Areas.Contains(area))
        {
            return;
        }
        if (!_services.Dialogs.Confirm(
                $"Remove {area.Name}? Its measurements go with it; drawing it again measures the photos again."))
        {
            return;
        }
        PlantAreas.Remove(_folder, area.Id);
        RefreshPlants();
        Say($"{area.Name} removed");
        if (IsTrendsOpen)
        {
            _ = Trends.LoadAsync();
        }
    });

    /// <summary>After the camera moves: the next area drawn starts a new set from the photo on screen.</summary>
    [RelayCommand]
    private void NewAreaSet()
    {
        if (!IsEditingAreas || Current is null)
        {
            return;
        }
        _newAreaSet = true;
        Say("the next area you draw starts new areas from this photo on; earlier photos keep theirs", 6);
    }

    /// <summary>Opens a flagged photo from the trends panel, whatever list it is in.</summary>
    [RelayCommand]
    private void OpenFlag(FlagItem item) => Attempt(() =>
    {
        CommitNote();
        foreach (var photo in Photos)
        {
            photo.IsSelected = false;
        }
        _loading = true;
        Filter = PhotoFilter.Everything;
        SelectedDay = null;
        _loading = false;
        IsGrid = false;
        Reload(item.PhotoId);
    });

    private void RefreshPlants()
    {
        if (_folder is null || Current is not { } photo || IsGrid)
        {
            Areas = [];
            PlantLines = [];
            return;
        }
        Areas = PlantAreas.Of(_folder, photo.PhotoId);
        PlantLines = [.. GrowCam.Core.Measuring.Trends.ForPhoto(_folder, photo.PhotoId).Select(TrendsViewModel.Line)];
    }

    private void OnMeasured()
    {
        Attempt(RefreshPlants);
        if (IsTrendsOpen)
        {
            _ = Trends.LoadAsync();
        }
    }
}
