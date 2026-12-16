using GrowCam.Core.Backup;
using GrowCam.Core.Data;
using GrowCam.Core.Gaps;
using GrowCam.Core.Ingest;
using GrowCam.Core.Measuring;
using GrowCam.Core.Settings;

namespace GrowCam.Core.Sync;

public sealed record SyncOptions(bool DryRun = false, bool Ingest = true, int ExpectedPerDay = GapReport.ExpectedPerDay);

/// <summary>A sync and what follows it. Ingest, Backup and Measure are null when they were not run.</summary>
public sealed record SyncReport(SyncSummary Summary, IngestResult? Ingest, string? Backup, IReadOnlyList<Gap> Gaps)
{
    public MeasureResult? Measure { get; init; }
}

/// <summary>
/// The whole "get the new photos" step: the verified sync, then the dataset is updated and backed
/// up and the gaps are listed. Only one real sync can run on a data folder at a time, whether it
/// was started by the app or the command line.
/// </summary>
public static class SyncSession
{
    public const string LockFile = "sync.lock";

    public static SyncReport Run(IRemote remote, DataFolder folder, SyncOptions options, Action<string>? log = null,
        Func<string, long>? freeBytes = null)
    {
        var engine = new SyncEngine(remote, folder, freeBytes);
        if (options.DryRun)
        {
            return new SyncReport(engine.Run(dryRun: true, log), null, null,
                GapReport.Build(folder, options.ExpectedPerDay));
        }

        using var held = Acquire(folder);
        var summary = engine.Run(dryRun: false, log);
        IngestResult? ingest = null;
        string? backup = null;
        MeasureResult? measure = null;
        if (options.Ingest)
        {
            Dataset.Initialize(folder);
            ingest = Ingester.Ingest(folder);
            backup = DatasetBackup.Create(folder);
            measure = Measurer.Run(folder); // the new photos' plant areas
        }
        return new SyncReport(summary, ingest, backup, GapReport.Build(folder, options.ExpectedPerDay))
        {
            Measure = measure,
        };
    }

    private static FileStream Acquire(DataFolder folder)
    {
        try
        {
            return new FileStream(Path.Combine(folder.Root, LockFile), FileMode.OpenOrCreate, FileAccess.Write,
                FileShare.None, bufferSize: 1, FileOptions.DeleteOnClose);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new SyncException("a sync is already running", error);
        }
    }
}
