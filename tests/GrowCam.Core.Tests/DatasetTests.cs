using GrowCam.Core;
using GrowCam.Core.Backup;
using GrowCam.Core.Data;
using GrowCam.Core.Export;
using GrowCam.Core.Ingest;
using GrowCam.Core.Settings;
using GrowCam.Core.Stats;
using Microsoft.Data.Sqlite;

namespace GrowCam.Tests;

public abstract class DataTestBase : IDisposable
{
    protected TempData Data { get; } = new();

    protected DataFolder Folder => Data.Folder;

    public void Dispose() => Data.Dispose();

    protected IngestResult Ingest() => Ingester.Ingest(Folder);

    protected long Count(string table) => Scalar($"SELECT COUNT(*) FROM {table}");

    protected long Scalar(string sql) => Convert.ToInt64(Value(sql));

    protected object? Value(string sql, string? path = null)
    {
        using var connection = new SqliteConnection($"Data Source={path ?? Folder.DatabasePath};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    protected void Run(string sql) => Value(sql);

    protected IReadOnlyList<string> QueueIds(string? day = null, bool darkOnly = false)
    {
        using var dataset = Data.Open();
        return [.. dataset.Photos.Queue(day, darkOnly).Select(p => p.PhotoId)];
    }

    protected void AddLabel(string photoId, string value, LabelKind kind = LabelKind.Health)
    {
        using var dataset = Data.Open();
        dataset.Labels.Add(photoId, kind, value);
    }

    protected void SetUsable(string photoId, string? value)
    {
        using var dataset = Data.Open();
        dataset.Photos.SetUsable(photoId, value);
    }
}

public sealed class InitTests : DataTestBase
{
    [Fact]
    public void InitIsRepeatableAndSetsTheVersion()
    {
        Dataset.Initialize(Folder);
        Assert.Equal(Schema.Version, Scalar("PRAGMA user_version"));
        Assert.All(DataFolder.Subfolders, name => Assert.True(Directory.Exists(Path.Combine(Data.Root, name))));
    }

    [Fact]
    public void AMissingRootIsRefusedAndNothingIsCreated()
    {
        var gone = Path.Combine(Data.Base, "no-drive", "grow-cam");
        Assert.Throws<GrowCamException>(() => DataFolder.Open(gone));
        Assert.False(Directory.Exists(Path.GetDirectoryName(gone)));
    }

    [Fact]
    public void OtherOperationsNeedInitFirst()
    {
        using var empty = new TempData(initialize: false);
        Assert.Throws<GrowCamException>(() => Dataset.Open(empty.Folder));
        Assert.Throws<GrowCamException>(() => Ingester.Ingest(empty.Folder));
        Assert.Throws<GrowCamException>(() => DatasetBackup.Create(empty.Folder));
        Assert.Throws<GrowCamException>(() => Ingester.Rebuild(empty.Folder));
        Assert.False(File.Exists(empty.Folder.DatabasePath));
    }

    [Fact]
    public void ADatabaseWithAnotherVersionIsRefusedAndLeftAlone()
    {
        Run("PRAGMA user_version = 99");
        var opened = Assert.Throws<GrowCamException>(() => Dataset.Open(Folder));
        Assert.Contains("schema version 99", opened.Message);
        Assert.Throws<GrowCamException>(() => Dataset.Initialize(Folder));
        Assert.Equal(99, Scalar("PRAGMA user_version"));
    }

    [Theory]
    [InlineData(@"C:\grow-cam", "C:", true)]
    [InlineData(@"c:\anything\at\all", "C:", true)]
    [InlineData(@"\\?\C:\grow-cam", "C:", true)]
    [InlineData(@"D:\grow-cam", "C:", false)]
    [InlineData(@"C:\grow-cam", null, false)]
    public void TheSystemDriveIsRefused(string root, string? systemDrive, bool refused)
    {
        var error = Record.Exception(() => SystemDriveGuard.Check(root, systemDrive));
        Assert.Equal(refused, error is GrowCamException);
    }
}

public sealed class IngestTests : DataTestBase
{
    [Fact]
    public void IngestingTwiceGivesNoDuplicates()
    {
        Data.Add("big_a");
        Data.Add("big_b", status: "failed");
        var first = Ingest();
        var second = Ingest();
        Assert.Equal((2, 0), (first.Added, first.Updated));
        Assert.Equal((0, 2), (second.Added, second.Updated));
        Assert.Equal(2, Count("photos"));
    }

    [Fact]
    public void FieldsAreStoredWithRelativePaths()
    {
        Data.Add("big_a");
        Ingest();
        Assert.Equal("big/2026-12-02/big_a.jpg", Value("SELECT file FROM photos"));
        Assert.Equal("ok", Value("SELECT status FROM photos"));
        Assert.Equal(1000L, Value("SELECT focus FROM photos"));
        Assert.Equal(1L, Value("SELECT light_seen FROM photos"));
        Assert.Contains("\"photo_id\":\"big_a\"", (string)Value("SELECT raw_json FROM photos")!);
    }

    [Fact]
    public void AFailedRecordHasNoFile()
    {
        Data.Add("big_f", status: "failed");
        Ingest();
        Assert.Equal(DBNull.Value, Value("SELECT file FROM photos"));
        Assert.Equal("boom", Value("SELECT error FROM photos"));
    }

    [Fact]
    public void BadJsonIsReportedAndSkipped()
    {
        Data.Add("big_a");
        var folder = Data.Add("big_b");
        File.WriteAllText(Path.Combine(folder, "big_b.json"), "{not json");
        File.WriteAllText(Path.Combine(folder, "big_c.json"), """{"photo_id": "big_c"}""");
        File.WriteAllText(Path.Combine(folder, "big_d.json"), "[1, 2]");
        var result = Ingest();
        Assert.Equal((1, 3), (result.Added, result.Bad));
        Assert.Equal(3, result.Problems.Count);
        Assert.Equal(1, Count("photos"));
    }

    [Fact]
    public void ARecordWhosePhotoIsMissingIsReported()
    {
        var folder = Data.Add("big_a");
        File.Delete(Path.Combine(folder, "big_a.jpg"));
        var result = Ingest();
        Assert.Equal((0, 1), (result.Added, result.Bad));
        Assert.Contains("missing", result.Problems[0]);
    }

    [Fact]
    public void TheUsableMarkAndFirstIngestTimeSurviveIngestingAgain()
    {
        Data.Add("big_a");
        Ingest();
        SetUsable("big_a", "bad");
        Run("UPDATE photos SET ingested_ts = 1");
        Ingest();
        Assert.Equal("bad", Value("SELECT usable FROM photos"));
        Assert.Equal(1.0, Value("SELECT ingested_ts FROM photos"));
    }
}

public sealed class LabelTests : DataTestBase
{
    public LabelTests()
    {
        foreach (var letter in "abc")
        {
            Data.Add($"big_{letter}", ts: TempData.BaseTs + letter);
        }
        Ingest();
    }

    private object? Current(string photoId, string kind = "health") =>
        Value($"SELECT value FROM current_labels WHERE photo_id='{photoId}' AND kind='{kind}'");

    [Fact]
    public void TheLatestLabelWinsAndHistoryIsKept()
    {
        AddLabel("big_a", "healthy");
        AddLabel("big_a", "stressed");
        Assert.Equal("stressed", Current("big_a"));
        Assert.Equal(2, Count("labels"));
    }

    [Fact]
    public void KindsAreIndependent()
    {
        AddLabel("big_a", "stressed");
        AddLabel("big_a", "nutrient", LabelKind.StressType);
        Assert.Equal("stressed", Current("big_a"));
        Assert.Equal("nutrient", Current("big_a", "stress_type"));
    }

    [Fact]
    public void InvalidLabelsAreRejected()
    {
        Assert.Throws<GrowCamException>(() => AddLabel("big_a", "sick"));
        Assert.Throws<GrowCamException>(() => AddLabel("big_a", "boredom", LabelKind.StressType));
        Assert.Throws<GrowCamException>(() => LabelText.ParseKind("mood"));
        Assert.Equal(0, Count("labels"));
    }

    [Fact]
    public void AnUnknownPhotoIsRejectedByTheForeignKey() =>
        Assert.Throws<SqliteException>(() => AddLabel("nope", "healthy"));

    [Fact]
    public void TheQueueSkipsLabeledBadAndFailedPhotos()
    {
        Data.Add("big_x", status: "failed");
        Data.Add("big_d", ts: TempData.BaseTs + 500);
        Ingest();
        Assert.Equal(["big_a", "big_b", "big_c", "big_d"], QueueIds());
        AddLabel("big_a", "unsure"); // unsure is still a decision
        SetUsable("big_b", "bad");
        Assert.Equal(["big_c", "big_d"], QueueIds());
    }

    [Fact]
    public void TheQueueFiltersByDayAndDarkness()
    {
        Data.Add("big_n", lightDay: TempData.Day2, lightSeen: 0, ts: TempData.BaseTs + 99999);
        Ingest();
        Assert.Equal(["big_n"], QueueIds(TempData.Day2));
        Assert.Equal(["big_n"], QueueIds(darkOnly: true));
    }

    [Fact]
    public void RebuildKeepsLabelsAndMarks()
    {
        AddLabel("big_a", "healthy");
        SetUsable("big_b", "bad");
        var result = Ingester.Rebuild(Folder);
        Assert.Equal((3, 0), (result.Added, result.Bad));
        Assert.Equal(1, Count("labels"));
        Assert.Equal("bad", Value("SELECT usable FROM photos WHERE photo_id='big_b'"));
    }

    [Fact]
    public void RebuildReportsLabelsWhosePhotoLeftTheArchive()
    {
        AddLabel("big_a", "healthy");
        var folder = Path.Combine(Data.Root, "archive", "big", TempData.Day1);
        File.Delete(Path.Combine(folder, "big_a.json"));
        File.Delete(Path.Combine(folder, "big_a.jpg"));
        var result = Ingester.Rebuild(Folder);
        Assert.Contains(result.Problems, p => p.Contains("not in the archive"));
        Assert.Equal(1, Count("labels"));
    }

    [Fact]
    public void AnInterruptedRebuildChangesNothing()
    {
        SetUsable("big_b", "bad");
        Run("CREATE TRIGGER stop BEFORE INSERT ON photos BEGIN SELECT RAISE(ABORT, 'interrupted'); END");
        Assert.Throws<SqliteException>(() => Ingester.Rebuild(Folder));
        Assert.Equal(3, Count("photos"));
        Assert.Equal("bad", Value("SELECT usable FROM photos WHERE photo_id='big_b'"));
    }
}

public sealed class BackupTests : DataTestBase
{
    private string Backups => Folder.Backups;

    [Fact]
    public void ABackupIsAReadableCopy()
    {
        Data.Add("big_a");
        Ingest();
        var path = DatasetBackup.Create(Folder, new DateOnly(2026, 12, 3));
        Assert.Equal("dataset-2026-12-03.db", Path.GetFileName(path));
        Assert.Equal(1L, Value("SELECT COUNT(*) FROM photos", path));
        Assert.Empty(Directory.GetFiles(Backups, "*.part"));
    }

    [Fact]
    public void OnlyTheNewestThirtyAreKept()
    {
        for (var day = 1; day <= 28; day++)
        {
            DatasetBackup.Create(Folder, new DateOnly(2026, 11, day));
        }
        for (var day = 1; day <= 5; day++)
        {
            DatasetBackup.Create(Folder, new DateOnly(2026, 12, day));
        }
        var names = Directory.GetFiles(Backups, "dataset-*.db").Select(Path.GetFileName).Order().ToList();
        Assert.Equal(30, names.Count);
        Assert.Equal("dataset-2026-11-04.db", names[0]);
        Assert.Equal("dataset-2026-12-05.db", names[^1]);
    }

    [Fact]
    public void ASameDayBackupReplacesTheCopy()
    {
        DatasetBackup.Create(Folder, new DateOnly(2026, 12, 3));
        DatasetBackup.Create(Folder, new DateOnly(2026, 12, 3));
        Assert.Single(Directory.GetFiles(Backups, "dataset-*.db"));
    }
}

public sealed class StatsExportTests : DataTestBase
{
    public StatsExportTests()
    {
        Data.Add("big_a", ts: TempData.BaseTs);
        Data.Add("big_b", ts: TempData.BaseTs + 1);
        Data.Add("big_c", lightDay: TempData.Day2, ts: TempData.BaseTs + 2);
        Data.Add("big_f", lightDay: TempData.Day2, status: "failed", ts: TempData.BaseTs + 9);
        Ingest();
    }

    private IReadOnlyList<DayStats> Days()
    {
        using var dataset = Data.Open();
        return DatasetStats.PerDay(dataset);
    }

    private IReadOnlyList<TrainingRow> Rows()
    {
        using var dataset = Data.Open();
        return TrainingExport.Rows(dataset, Folder);
    }

    [Fact]
    public void Stats()
    {
        AddLabel("big_a", "healthy");
        SetUsable("big_b", "bad");
        var days = Days();
        Assert.Equal(new DayStats(TempData.Day1, 2, 0, 1, 1, 0), days[0]);
        Assert.Equal(new DayStats(TempData.Day2, 1, 1, 0, 0, 1), days[1]);
        Assert.Contains("total", DatasetStats.Table(days));
    }

    [Fact]
    public void StatsWithNoMarksAtAll()
    {
        var days = Days();
        Assert.All(days, d => Assert.Equal((0, 0), (d.Bad, d.Labeled)));
        Assert.Contains(TempData.Day1, DatasetStats.Table(days));
    }

    [Fact]
    public void StatsOnAnEmptyDataset()
    {
        using var empty = new TempData();
        using var dataset = empty.Open();
        Assert.Equal("no photos in the dataset", DatasetStats.Table(DatasetStats.PerDay(dataset)));
    }

    [Fact]
    public void ExportHasOnlyDecidedUsablePhotos()
    {
        AddLabel("big_a", "healthy");
        AddLabel("big_b", "stressed");
        AddLabel("big_c", "unsure");
        SetUsable("big_b", "bad");
        AddLabel("big_a", "stressed"); // relabeled
        var row = Assert.Single(Rows());
        Assert.Equal(("big_a.jpg", "stressed", TempData.Day1), (Path.GetFileName(row.Path), row.Label, row.LightDay));
        Assert.Equal(Path.Combine(Data.Root, "archive", "big", TempData.Day1, "big_a.jpg"), row.Path);
    }

    [Fact]
    public void ExportCsvUsesLineFeedsAndQuotesWhenNeeded()
    {
        var output = new StringWriter();
        TrainingExport.WriteCsv([new TrainingRow(@"D:\a,b\x.jpg", "healthy", "2026-12-02")], output);
        Assert.Equal("path,label,light_day\n\"D:\\a,b\\x.jpg\",healthy,2026-12-02\n", output.ToString());
    }
}
