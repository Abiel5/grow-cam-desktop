using System.Windows;
using GrowCam.App.ViewModels;
using GrowCam.Core.Settings;
using Microsoft.Win32;

namespace GrowCam.App;

public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _model;

    public SettingsWindow(SettingsViewModel model)
    {
        InitializeComponent();
        DataContext = _model = model;
    }

    public AppSettings? Result { get; private set; }

    private void BrowseData(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Data folder" };
        if (dialog.ShowDialog(this) == true)
        {
            _model.DataRoot = dialog.FolderName;
        }
    }

    private void BrowseGuide(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Labeling guide", Filter = "Markdown|*.md|All files|*.*" };
        if (dialog.ShowDialog(this) == true)
        {
            _model.GuidePath = dialog.FileName;
        }
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        Result = _model.Validate();
        if (Result is not null)
        {
            DialogResult = true;
        }
    }
}
