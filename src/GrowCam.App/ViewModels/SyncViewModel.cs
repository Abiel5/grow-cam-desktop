using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GrowCam.Core.Settings;
using GrowCam.Core.Sync;

namespace GrowCam.App.ViewModels;

public sealed record SyncLine(string Text, bool IsProblem = false);

/// <summary>The sync panel: a preview that changes nothing, then the verified sync.</summary>
public sealed partial class SyncViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly Func<DataFolder?> _folder;

    [ObservableProperty]
    private string _status = "";

    [ObservableProperty]
    private bool _isProblem;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCheck))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    private bool _canSync;

    public SyncViewModel(AppServices services, Func<DataFolder?> folder)
    {
        _services = services;
        _folder = folder;
    }

    /// <summary>Raised after a real sync, when there may be new photos.</summary>
    public event Action? Synced;

    public ObservableCollection<SyncLine> Lines { get; } = [];

    public bool CanCheck => !IsBusy;

    [RelayCommand]
    public async Task CheckAsync()
    {
        if (IsBusy || _folder() is not { } folder)
        {
            return;
        }
        Begin("Checking the camera Pi...");
        try
        {
            var report = await Task.Run(() =>
                SyncSession.Run(_services.Remote(), folder, new SyncOptions(DryRun: true)));
            var waiting = report.Summary.Waiting;
            var nothing = waiting == 0 && report.Summary.Would.Count == 0;
            Status = nothing
                ? "Nothing is waiting on the camera Pi."
                : $"{waiting} photo record{(waiting == 1 ? "" : "s")} waiting on the camera Pi. Each is copied, "
                  + "checked by SHA-256 against the Pi, and deleted from the Pi only after it matches.";
            foreach (var problem in report.Summary.Errors)
            {
                Lines.Add(new SyncLine(problem, true));
            }
            CanSync = !nothing;
        }
        catch (Exception error)
        {
            Fail(error.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanSync))]
    public async Task RunAsync()
    {
        if (IsBusy || !CanSync || _folder() is not { } folder)
        {
            return;
        }
        Begin("Syncing...");
        try
        {
            var report = await Task.Run(() => SyncSession.Run(_services.Remote(), folder, new SyncOptions(),
                line => _services.Post(() => Lines.Add(new SyncLine(line.Trim())))));
            Show(report);
            Synced?.Invoke();
        }
        catch (Exception error)
        {
            Fail($"{error.Message} Nothing was deleted from the Pi unless it is listed as verified.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Begin(string status)
    {
        IsBusy = true;
        CanSync = false;
        IsProblem = false;
        Status = status;
        Lines.Clear();
    }

    private void Fail(string message)
    {
        IsProblem = true;
        Status = message;
    }

    private void Show(SyncReport report)
    {
        var summary = report.Summary;
        Status = $"Done. Copied {summary.Copied} file(s), verified {summary.Verified}, removed {summary.Deleted} "
                 + $"record(s) from the Pi, {summary.Skipped} already archived.";
        if (report.Ingest is { } ingest)
        {
            Lines.Add(new SyncLine($"Added {ingest.Added} photo(s) to the dataset ({ingest.Updated} refreshed)."));
            foreach (var problem in ingest.Problems)
            {
                Lines.Add(new SyncLine(problem, true));
            }
        }
        if (report.Backup is { } backup)
        {
            Lines.Add(new SyncLine($"Backup: {backup}"));
        }
        if (report.Measure is { } measure)
        {
            Lines.Add(new SyncLine($"Plants: {measure.Summary}."));
            foreach (var problem in measure.Problems)
            {
                Lines.Add(new SyncLine(problem, true));
            }
        }
        foreach (var problem in summary.Errors)
        {
            Lines.Add(new SyncLine($"Left on the Pi: {problem}", true));
        }
        IsProblem = summary.Errors.Count > 0;
        Lines.Add(new SyncLine(report.Gaps.Count == 0
            ? "No gaps in the photo record."
            : "Gaps in the photo record:"));
        foreach (var gap in report.Gaps)
        {
            Lines.Add(new SyncLine("  " + gap));
        }
    }
}
