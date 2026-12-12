using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using GrowCam.App.ViewModels;
using GrowCam.Core.Settings;

namespace GrowCam.App;

public partial class MainWindow : Window
{
    private const double GridCellWidth = 230;

    private readonly MainViewModel _model;
    private readonly string? _systemDrive;
    private readonly DispatcherTimer _toastTimer = new();

    public MainWindow(MainViewModel model, string? systemDrive)
    {
        InitializeComponent();
        _model = model;
        _systemDrive = systemDrive;
        DataContext = model;

        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastBox.Visibility = Visibility.Collapsed;
        };
        model.PropertyChanged += OnModelChanged;
        model.Sync.Lines.CollectionChanged += (_, _) => SyncScroll.ScrollToEnd();
        GridList.SizeChanged += (_, e) => model.GridColumns = Math.Max(1, (int)(e.NewSize.Width / GridCellWidth));

        // In the side-by-side view both photos are zoomed and panned together.
        Earlier.ViewChanged += (_, _) => Latest.Follow(Earlier.Framing!.Value);
        Latest.ViewChanged += (_, _) => Earlier.Follow(Latest.Framing!.Value);
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.Toast) when _model.Toast is { } toast:
                ToastText.Text = toast.Text;
                ToastBox.Visibility = Visibility.Visible;
                _toastTimer.Interval = TimeSpan.FromSeconds(toast.Seconds);
                _toastTimer.Stop();
                _toastTimer.Start();
                break;
            case nameof(MainViewModel.IsEditingNote):
                if (_model.IsEditingNote)
                {
                    Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
                    {
                        NoteBox.Focus();
                        NoteBox.SelectAll();
                    });
                }
                else if (NoteBox.IsKeyboardFocused)
                {
                    Keyboard.ClearFocus();
                    Focus();
                }
                break;
            case nameof(MainViewModel.Comparing):
                // Loaded only while comparing, so it does not follow the photo in the background.
                Latest.Photo = _model.IsComparing ? _model.Current : null;
                break;
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.OriginalSource is TextBox)
        {
            if (e.Key == Key.Enter)
            {
                _model.SaveNote();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                _model.HandleKey(AppKey.Escape);
                e.Handled = true;
            }
            return;
        }
        if (FilterBox.IsDropDownOpen || DayBox.IsDropDownOpen
            || KeyMap.Map(e.Key, Keyboard.Modifiers) is not { } key)
        {
            return;
        }
        e.Handled = true;
        if (!e.IsRepeat || KeyMap.Repeats(key))
        {
            _model.HandleKey(key);
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_model.Sync.IsBusy)
        {
            e.Cancel = MessageBox.Show(this,
                "A sync is running. Closing now is safe, and the next sync finishes the job. Close anyway?",
                Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes;
        }
    }

    private void Retry(object sender, RoutedEventArgs e) => _model.Open();

    private void OpenSettings(object sender, RoutedEventArgs e)
    {
        var window = new SettingsWindow(new SettingsViewModel(_model.Settings, _systemDrive)) { Owner = this };
        if (window.ShowDialog() == true && window.Result is { } settings)
        {
            settings.Save(AppSettings.DefaultFile);
            _model.Open(settings);
        }
    }
}
