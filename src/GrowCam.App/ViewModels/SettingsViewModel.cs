using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using GrowCam.Core;
using GrowCam.Core.Settings;

namespace GrowCam.App.ViewModels;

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
    }

    /// <summary>The settings as entered, or null with <see cref="Error"/> saying why they cannot be used.</summary>
    public AppSettings? Validate()
    {
        Error = null;
        try
        {
            var folder = DataFolder.Open(DataRoot.Trim());
            SystemDriveGuard.Check(folder.Root, _systemDrive);
            return new AppSettings(folder.Root, GuidePath.Trim());
        }
        catch (Exception problem) when (problem is GrowCamException or ArgumentException or IOException)
        {
            Error = problem.Message;
            return null;
        }
    }
}
