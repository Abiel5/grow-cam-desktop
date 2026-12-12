using System.Diagnostics;
using GrowCam.Core;
using GrowCam.Core.Gaps;
using GrowCam.Core.Settings;
using GrowCam.Core.Sync;

namespace GrowCam.Tests;

public abstract class SyncTestBase : IDisposable
{
    protected SyncTestBase() => Pi = new FolderRemote(Path.Combine(Data.Base, "pi-outbox"));

    protected TempData Data { get; } = new(initialize: false);
    protected FolderRemote Pi { get; }

    public void Dispose() => Data.Dispose();

    protected SyncSummary Sync(bool dryRun = false, Func<string, long>? freeBytes = null) =>
        new SyncEngine(Pi, Data.Folder, freeBytes).Run(dryRun);

    protected IReadOnlyList<string> Archived() => Data.ArchivedFiles();

    protected string InArchive(string relative) => Path.Combine(Data.Root, "archive", relative);

    protected void Archive(string relative, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(InArchive(relative))!);
        File.WriteAllText(InArchive(relative), text);
    }
}

public sealed class BasicSyncTests : SyncTestBase
{
    [Fact]
    public void PairsAreCopiedVerifiedAndRemovedFromThePi()
    {
        Pi.AddPair("big_a", "AAA"u8.ToArray());
        Pi.AddPair("big_b", "BBB"u8.ToArray(), lightDay: TempData.Day2);
        var summary = Sync();
        Assert.Equal((4, 4, 2), (summary.Copied, summary.Verified, summary.Deleted));
        Assert.Empty(summary.Errors);
        Assert.Equal(["big/2026-12-02/big_a.jpg", "big/2026-12-02/big_a.json",
            "big/2026-12-03/big_b.jpg", "big/2026-12-03/big_b.json"], Archived());
        Assert.Equal("AAA", File.ReadAllText(InArchive("big/2026-12-02/big_a.jpg")));
        Assert.Empty(Pi.Names());
    }

    [Fact]
    public void AFailedRecordHasNoPhotoAndStillMoves()
    {
        Pi.AddPair("big_f", status: "failed");
        var summary = Sync();
        Assert.Equal((1, 1), (summary.Copied, summary.Deleted));
        Assert.Equal(["big/2026-12-02/big_f.json"], Archived());
    }

    [Fact]
    public void TheJsonIsDeletedBeforeThePhoto()
    {
        Pi.AddPair("big_a");
        Sync();
        Assert.Equal(["big_a.json", "big_a.jpg"], Pi.Deleted);
    }

    [Fact]
    public void RunningAgainDoesNothing()
    {
        Pi.AddPair("big_a");
        Sync();
        var before = Archived();
        var summary = Sync();
        Assert.Equal((0, 0), (summary.Copied, summary.Deleted));
        Assert.Empty(summary.Errors);
        Assert.Equal(before, Archived());
    }

    [Fact]
    public void UnfinishedFilesOnThePiAreNeverTouched()
    {
        Pi.AddPair("big_a");
        Pi.Write("big_x.jpg.part", "in progress");
        Pi.Write("big_y.json.tmp", "{}");
        Sync();
        Assert.Equal(["big_x.jpg.part", "big_y.json.tmp"], Pi.Names());
    }
}

public sealed class SyncSafetyTests : SyncTestBase
{
    [Fact]
    public void ADamagedCopyKeepsThePiFiles()
    {
        Pi.AddPair("big_a");
        Pi.AddPair("big_b");
        Pi.Corrupt.Add("big_a.jpg");
        var summary = Sync();
        Assert.Equal(1, summary.Deleted);
        Assert.Contains("big_a", Assert.Single(summary.Errors));
        Assert.Equal(["big_a.jpg", "big_a.json"], Pi.Names());
        Assert.DoesNotContain(Archived(), p => p.EndsWith(".part") || p.EndsWith("big_a.jpg"));
    }

    [Fact]
    public void AnInterruptedSyncResumesWithoutLossOrDuplicates()
    {
        Pi.AddPair("big_a", "AAA"u8.ToArray());
        Pi.AddPair("big_b", "BBB"u8.ToArray());
        Pi.AddPair("big_c", "CCC"u8.ToArray());
        Pi.DieOnFetch = 4; // drops while copying big_b's JSON, after big_a is done
        Assert.Throws<OperationCanceledException>(() => Sync());
        Assert.Equal(4, Pi.Names().Count); // big_a is gone, the rest are safe
        Pi.DieOnFetch = 0;
        var summary = Sync();
        Assert.Empty(summary.Errors);
        Assert.Empty(Pi.Names());
        Assert.Equal(6, Archived().Count);
        Assert.DoesNotContain(Archived(), p => p.EndsWith(".part"));
        foreach (var (id, text) in new[] { ("a", "AAA"), ("b", "BBB"), ("c", "CCC") })
        {
            Assert.Equal(text, File.ReadAllText(InArchive($"big/2026-12-02/big_{id}.jpg")));
        }
    }

    [Fact]
    public void AnInterruptedDeleteIsCleanedUpNextTime()
    {
        Pi.AddPair("big_a");
        Sync();
        Pi.AddPair("big_a"); // as if the Pi still held a pair whose copy is archived
        File.Delete(Pi.Path("big_a.json")); // the JSON was deleted first, then it dropped
        var summary = Sync();
        Assert.Equal(1, summary.Deleted);
        Assert.Empty(summary.Errors);
        Assert.Empty(Pi.Names());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADifferentArchivedFileStopsEverything(bool dryRun)
    {
        Pi.AddPair("big_a", "new"u8.ToArray());
        Pi.AddPair("big_b");
        Archive("big/2026-12-02/big_a.jpg", "something else");
        Assert.Throws<SyncConflictException>(() => Sync(dryRun));
        Assert.Equal(4, Pi.Names().Count);
        Assert.Equal("something else", File.ReadAllText(InArchive("big/2026-12-02/big_a.jpg")));
    }

    [Fact]
    public void AConflictOnALaterRecordLeavesBothSidesUntouched()
    {
        Pi.AddPair("big_a");
        Pi.AddPair("big_z", "new"u8.ToArray());
        Archive("big/2026-12-02/big_z.jpg", "something else");
        Archive("big/2026-12-02/old.jpg.part", "x");
        Assert.Throws<SyncConflictException>(() => Sync());
        Assert.Equal(4, Pi.Names().Count);
        Assert.Empty(Pi.Deleted);
        Assert.Equal(0, Pi.Fetches);
        Assert.Equal(["big/2026-12-02/big_z.jpg", "big/2026-12-02/old.jpg.part"], Archived());
    }

    [Fact]
    public void AnIdenticalArchivedFileIsSkippedNotCopiedAgain()
    {
        Pi.AddPair("big_a", "same"u8.ToArray());
        Archive("big/2026-12-02/big_a.jpg", "same");
        var summary = Sync();
        Assert.Equal((1, 1, 1), (summary.Skipped, summary.Copied, summary.Deleted)); // the JSON is copied
    }

    [Fact]
    public void StalePartFilesFromAnEarlierRunAreCleared()
    {
        Pi.AddPair("big_a");
        Archive("big/2026-12-02/old.jpg.part", "x");
        Sync();
        Assert.DoesNotContain("big/2026-12-02/old.jpg.part", Archived());
    }

    [Fact]
    public void AMissingDriveStopsBeforeThePiIsAsked()
    {
        var gone = Path.Combine(Data.Base, "unplugged", "grow-cam");
        Assert.Throws<GrowCamException>(() => DataFolder.Open(gone));
        Assert.False(Directory.Exists(Path.GetDirectoryName(gone)));
    }

    [Fact]
    public void NotEnoughSpaceStopsBeforeCopying()
    {
        Pi.AddPair("big_a");
        Assert.Throws<SyncException>(() => Sync(freeBytes: _ => SyncEngine.FreeMargin));
        Assert.Equal(2, Pi.Names().Count);
        Assert.Empty(Archived());
    }

    [Fact]
    public void BadRecordsAreLeftOnThePi()
    {
        Pi.AddPair("big_a");
        Pi.Write("big_bad.json", "{nope");
        Pi.Write("big_evil.json", TempData.Record("big_evil", tent: ".."));
        Pi.Write("big_mismatch.json", TempData.Record("big_other"));
        Pi.Write("big_lonely.jpg", "no record");
        var summary = Sync();
        Assert.Equal(1, summary.Deleted);
        Assert.Equal(4, summary.Errors.Count);
        Assert.Equal(["big_bad.json", "big_evil.json", "big_lonely.jpg", "big_mismatch.json"], Pi.Names());
        Assert.Equal(["big/2026-12-02/big_a.jpg", "big/2026-12-02/big_a.json"], Archived());
    }

    [Theory]
    [InlineData("..", TempData.Day1)]
    [InlineData("a/b", TempData.Day1)]
    [InlineData("big", "2026-12-02\n")]
    [InlineData("big", "today")]
    public void ARecordCannotChooseAnOddArchivePath(string tent, string lightDay)
    {
        Pi.Write("big_a.json", TempData.Record("big_a", tent, lightDay));
        Pi.Write("big_a.jpg", "x");
        var summary = Sync();
        Assert.Equal(0, summary.Deleted);
        Assert.Empty(Archived());
    }

    [Fact]
    public void ARecordWhosePhotoIsMissingIsReported()
    {
        Pi.AddPair("big_a");
        File.Delete(Pi.Path("big_a.jpg"));
        var summary = Sync();
        Assert.Equal((0, 1), (summary.Deleted, summary.Errors.Count));
        Assert.Equal(["big_a.json"], Pi.Names());
    }
}

public sealed class DryRunTests : SyncTestBase
{
    [Fact]
    public void ADryRunChangesNothing()
    {
        Pi.AddPair("big_a");
        Pi.AddPair("big_f", status: "failed");
        var summary = Sync(dryRun: true, freeBytes: _ => 0);
        Assert.Equal((0, 0, 2), (summary.Copied, summary.Deleted, summary.Waiting));
        Assert.Equal(5, summary.Would.Count);
        Assert.Equal(3, Pi.Names().Count);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Data.Root));
    }
}

public sealed class GapReportTests : SyncTestBase
{
    private void Put(string id, string day, string status = "ok") =>
        Archive($"big/{day}/{id}.json", TempData.Record(id, lightDay: day, status: status).ToJsonString());

    [Fact]
    public void GapsFailedCapturesAndMissingDays()
    {
        for (var i = 0; i < 5; i++)
        {
            Put($"d1_{i}", "2026-12-01");
        }
        for (var i = 0; i < 4; i++)
        {
            Put($"d3_{i}", "2026-12-03");
        }
        Put("d3_f", "2026-12-03", "failed");
        Put("d4_0", "2026-12-04");
        Put("d4_1", "2026-12-04");
        Archive("big/2026-12-04/list.json", "[1, 2]"); // not a record: ignored
        Assert.Equal(
            [
                "big 2026-12-02: 0 of 5 photos",
                "big 2026-12-03: 4 of 5 photos, 1 failed capture(s)",
                "big 2026-12-04: 2 of 5 photos (newest day, may still be in progress)",
            ],
            GapReport.Build(Data.Folder).Select(gap => gap.ToString()));
    }

    [Fact]
    public void NoPhotosNoReport() => Assert.Empty(GapReport.Build(Data.Folder));
}

public sealed class SyncSessionTests : SyncTestBase
{
    private SyncReport Run(SyncOptions? options = null) => SyncSession.Run(Pi, Data.Folder, options ?? new SyncOptions());

    [Fact]
    public void ADryRunReportsWhatIsWaitingAndChangesNothing()
    {
        Pi.AddPair("big_a");
        Pi.AddPair("big_f", status: "failed");
        var report = Run(new SyncOptions(DryRun: true));
        Assert.Equal(2, report.Summary.Waiting);
        Assert.Empty(report.Summary.Errors);
        Assert.Equal(3, Pi.Names().Count);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Data.Root));
    }

    [Fact]
    public void ASyncMovesIngestsBacksUpAndReports()
    {
        Pi.AddPair("big_a", Pictures.Jpeg());
        Pi.AddPair("big_b", Pictures.Jpeg(), ts: TempData.BaseTs + 3 * 3600);
        var report = Run();
        Assert.Equal((4, 4, 2), (report.Summary.Copied, report.Summary.Verified, report.Summary.Deleted));
        Assert.Equal(2, report.Ingest!.Added);
        Assert.True(File.Exists(report.Backup));
        Assert.Empty(Pi.Names());
        Assert.Contains("2 of 5 photos", Assert.Single(report.Gaps).ToString());
        Assert.False(File.Exists(Path.Combine(Data.Root, SyncSession.LockFile)));
    }

    [Fact]
    public void ASecondSyncDoesNothing()
    {
        Pi.AddPair("big_a", Pictures.Jpeg());
        Run();
        var report = Run();
        Assert.Equal((0, 0, 0), (report.Summary.Copied, report.Summary.Deleted, report.Ingest!.Added));
    }

    [Fact]
    public void WithoutIngestNoDatasetIsMade()
    {
        Pi.AddPair("big_a");
        var report = Run(new SyncOptions(Ingest: false));
        Assert.Null(report.Ingest);
        Assert.Null(report.Backup);
        Assert.False(File.Exists(Data.Folder.DatabasePath));
    }

    [Fact]
    public void OnlyOneSyncRunsAtATime()
    {
        using var held = new FileStream(Path.Combine(Data.Root, SyncSession.LockFile), FileMode.Create,
            FileAccess.Write, FileShare.None);
        Pi.AddPair("big_a");
        var error = Assert.Throws<SyncException>(() => Run());
        Assert.Contains("already running", error.Message);
        Assert.Equal(2, Pi.Names().Count);
    }
}

/// <summary>What is actually handed to ssh and scp.</summary>
public sealed class SshRemoteTests
{
    private readonly List<(string Program, string[] Arguments, string Folder)> _calls = [];

    private SshRemote Remote(string output = "", int exitCode = 0, string error = "") =>
        new(run: (ProcessStartInfo start, TimeSpan _) =>
        {
            _calls.Add((start.FileName, [.. start.ArgumentList], start.WorkingDirectory));
            return new ProcessResult(exitCode, System.Text.Encoding.UTF8.GetBytes(output), error);
        });

    [Fact]
    public void ListingSendsTheCommandAsOneArgument()
    {
        var files = Remote("a.jpg\t12\nodd name\t3\n").ListFiles();
        Assert.Equal(12, files["a.jpg"]);
        Assert.Equal(3, files["odd name"]);
        var call = Assert.Single(_calls);
        Assert.Equal("ssh", call.Program);
        Assert.Equal(
            ["-o", "BatchMode=yes", "growcam",
                @"cd grow-cam-data/outbox && find . -maxdepth 1 -type f -printf '%f\t%s\n'"],
            call.Arguments);
    }

    [Fact]
    public void HashesAreAskedForInChunksOfForty()
    {
        var names = Enumerable.Range(0, 41).Select(i => $"p{i}.jpg").ToList();
        var hashes = Remote("abc123  p0.jpg\n").Sha256(names);
        Assert.Equal("abc123", hashes["p0.jpg"]);
        Assert.Equal(2, _calls.Count);
        Assert.StartsWith("cd grow-cam-data/outbox && sha256sum -- p0.jpg p1.jpg ", _calls[0].Arguments[^1]);
    }

    [Fact]
    public void ScpRunsInTheDestinationFolderWithARelativeName()
    {
        var folder = Path.GetTempPath();
        Remote().Fetch("a.jpg", Path.Combine(folder, "a.jpg.part"));
        var call = Assert.Single(_calls);
        Assert.Equal("scp", call.Program);
        Assert.Equal(["-q", "-o", "BatchMode=yes", "growcam:grow-cam-data/outbox/a.jpg", "./a.jpg.part"],
            call.Arguments);
        Assert.Equal(Path.GetDirectoryName(Path.Combine(folder, "a.jpg.part")), call.Folder);
    }

    [Fact]
    public void DeleteKeepsTheOrder()
    {
        Remote().Delete(["a.json", "a.jpg"]);
        Assert.Equal("cd grow-cam-data/outbox && rm -f -- a.json a.jpg", _calls[0].Arguments[^1]);
    }

    [Theory]
    [InlineData("a b")]
    [InlineData("a;rm -rf x")]
    [InlineData("../x")]
    [InlineData("$(x)")]
    [InlineData("a\n")]
    [InlineData("..")]
    public void OddNamesNeverReachACommand(string name)
    {
        var remote = Remote();
        Assert.Throws<SyncException>(() => remote.Delete([name]));
        Assert.Throws<SyncException>(() => remote.Read(name));
        Assert.Throws<SyncException>(() => remote.Sha256([name]));
        Assert.Throws<SyncException>(() => remote.Fetch(name, Path.Combine(Path.GetTempPath(), "x.part")));
        Assert.Empty(_calls);
    }

    [Fact]
    public void AHostThatLooksLikeAnOptionIsRefused() =>
        Assert.Throws<SyncException>(() => new SshRemote("-oProxyCommand=x"));

    [Fact]
    public void AFailureCarriesSshsMessage()
    {
        var error = Assert.Throws<SyncException>(() => Remote(exitCode: 255, error: "connection refused").ListFiles());
        Assert.Contains("connection refused", error.Message);
    }

    [Fact]
    public void AProgramThatIsNotThereIsAHandledError() =>
        Assert.Throws<SyncException>(() => Processes.Run(new ProcessStartInfo("no-such-program-here"),
            TimeSpan.FromSeconds(5)));
}
