using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using GrowCam.Core;
using GrowCam.Core.Settings;

namespace GrowCam.App.ViewModels;

/// <summary>One "compare with" choice in the settings window.</summary>
public sealed partial class CompareChoice(int days, bool isChecked) : ObservableObject
{
    [ObservableProperty]
    private bool _isChecked = isChecked;

    public int Days { get; } = days;
    public string Text { get; } = AppSettings.Describe(days) + " earlier";
}

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly string? _systemDrive;

    [ObservableProperty]
    private string _dataRoot;

    [ObservableProperty]
    private string _guidePath;

    [ObservableProperty]
    private string? _error;

    public SettingsViewModel(AppSettings settings, string? systemDrive)
    {
        _dataRoot = settings.DataRoot;
        _guidePath = settings.GuidePath;
        _systemDrive = systemDrive;
        var chosen = settings.Comparisons;
        // A value set by hand in the file that the window does not offer is kept as a choice.
        CompareChoices = [.. AppSettings.CompareChoices.Union(chosen).Where(d => d > 0).Order()
            .Select(days => new CompareChoice(days, chosen.Contains(days)))];
    }

    public IReadOnlyList<CompareChoice> CompareChoices { get; }

    /// <summary>The settings as entered, or null with <see cref="Error"/> saying why they cannot be used.</summary>
    public AppSettings? Validate()
    {
        Error = null;
        try
        {
            var folder = DataFolder.Open(DataRoot.Trim());
            SystemDriveGuard.Check(folder.Root, _systemDrive);
            var days = CompareChoices.Where(c => c.IsChecked).Select(c => c.Days).ToList();
            return new AppSettings(folder.Root, GuidePath.Trim(),
                days.SequenceEqual(AppSettings.DefaultCompareDays) ? null : days);
        }
        catch (Exception problem) when (problem is GrowCamException or ArgumentException or IOException)
        {
            Error = problem.Message;
            return null;
        }
    }
}
