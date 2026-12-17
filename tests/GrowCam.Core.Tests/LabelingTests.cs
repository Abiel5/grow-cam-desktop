using GrowCam.Core;
using GrowCam.Core.Context;
using GrowCam.Core.Data;
using GrowCam.Core.Imaging;
using GrowCam.Core.Ingest;
using GrowCam.Core.Labeling;
using GrowCam.Core.Sync;

namespace GrowCam.Tests;

public abstract class LabelingTestBase : IDisposable
{
    protected const string Day1 = TempData.Day1;
    protected const string Day2 = TempData.Day2;

    protected TempData Data { get; } = new();

    protected LabelingService Service { get; private set; } = null!;

    public void Dispose() => Data.Dispose();

    protected void Add(string id, string day = Day1, double hours = 0, string tent = "big", string status = "ok",
        int lightSeen = 1) =>
        Data.Add(id, tent, day, TempData.BaseTs + hours * 3600, status, lightSeen, Pictures.Jpeg());

    protected LabelingService Start()
    {
        Ingester.Ingest(Data.Folder);
        return Service = new LabelingService(Data.Folder);
    }

    protected IReadOnlyList<string> Ids(PhotoFilter filter = PhotoFilter.NeedsLabel, string? day = null) =>
        [.. Service.Photos(filter, day).Photos.Select(p => p.PhotoId)];

    protected string? Health(string id) => Service.Photo(id).Health;

    protected string? Source(string id)
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection(
            $"Data Source={Data.Folder.DatabasePath};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT source FROM current_labels WHERE photo_id = '{id}' AND kind = 'health'";
        return command.ExecuteScalar() as string;
    }
}

public sealed class ListingTests : LabelingTestBase
{
    [Fact]
    public void NeedsLabelIsTheDefaultAndShrinksAsLabelsAreAdded()
    {
        Add("a");
        Add("b", hours: 1);
        Add("c", hours: 2);
        Start();
        Assert.Equal(["a", "b", "c"], Ids());
        Assert.Equal(3, Service.Photos().Left);
        Service.Label("a", LabelKind.Health, "healthy");
        Assert.Equal(["b", "c"], Ids());
        Assert.Equal(["a", "b", "c"], Ids(PhotoFilter.Everything));
        Assert.Equal(2, Service.Photos().Left);
    }

    [Fact]
    public void LightDayGroupingAndFilter()
    {
        Add("a", Day1, 0);
        Add("b", Day1, 1);
        Add("c", Day2, 24);
        Start();
        Assert.Equal(["c"], Ids(day: Day2));
        var days = Service.Days().ToDictionary(d => d.LightDay);
        Assert.Equal((2, 2), (days[Day1].Photos, days[Day1].Unlabeled));
        Assert.Equal(1, days[Day2].Photos);
        Service.Label("a", LabelKind.Health, "stressed");
        Assert.Equal([1L, 1L], Service.Days().Select(d => d.Unlabeled));
    }

    [Fact]
    public void TheDarkFilter()
    {
        Add("lit");
        Add("dark", hours: 1, lightSeen: 0);
        Start();
        Assert.Equal(["dark"], Ids(PhotoFilter.LikelyDark));
    }

    [Fact]
    public void FailedAndBadPhotosAreNotQueued()
    {
        Add("a");
        Add("f", hours: 1, status: "failed");
        Add("b", hours: 2);
        Start();
        Service.SetUsable("b", "bad");
        Assert.Equal(["a"], Ids());
    }

    [Fact]
    public void LabeledAndBadPhotosMakeUpTheDoneList()
    {
        Add("a");
        Add("b", hours: 1);
        Add("c", Day2, 24);
        Start();
        Service.Label("a", LabelKind.Health, "unsure");
        Service.SetUsable("b", "bad");
        Service.Label("c", LabelKind.Note, "a note alone does not count");
        Assert.Equal(["a", "b"], Ids(PhotoFilter.Labeled));
        Assert.Empty(Ids(PhotoFilter.Labeled, Day2));
        Assert.Equal((1, 2), Service.Counts());
    }

    [Fact]
    public void ABadDayIsRefused()
    {
        Start();
        Assert.Throws<GrowCamException>(() => Service.Photos(day: "yesterday"));
    }
}

public sealed class SingleAndDayLabelTests : LabelingTestBase
{
    public SingleAndDayLabelTests()
    {
        Add("a");
        Add("b", hours: 1);
        Add("c", hours: 2);
        Add("d", hours: 3);
        Start();
    }

    [Fact]
    public void SingleLabelsAndTypes()
    {
        Assert.Equal("stressed", Service.Label("a", LabelKind.Health, "stressed").Health);
        var view = Service.Label("a", LabelKind.StressType, "light");
        Assert.Equal(("stressed", "light"), (view.Health, view.StressType));
        Assert.True(Service.Label("a", LabelKind.OldDamage, "yes").OldDamage);
        Assert.False(Service.Label("a", LabelKind.OldDamage, "no").OldDamage);
        Assert.Equal("tip burn on the left", Service.Label("a", LabelKind.Note, "tip burn on the left").Note);
    }

    [Fact]
    public void InvalidInput()
    {
        Assert.Throws<GrowCamException>(() => Service.Label("a", LabelKind.Health, "sick"));
        Assert.Throws<GrowCamException>(() => Service.Label("nope", LabelKind.Health, "healthy"));
        Assert.Throws<GrowCamException>(() => Service.SetUsable("a", "maybe"));
        Assert.False(Service.CanUndo);
    }

    [Fact]
    public void LabelingADayTouchesOnlyUnlabeledLitUsablePhotos()
    {
        Add("e", hours: 4, lightSeen: 0); // dark, never labeled in bulk
        Add("g", hours: 5, day: Day2); // another day
        Start();
        Service.Label("a", LabelKind.Health, "stressed"); // a single label must survive
        Service.SetUsable("b", "bad");
        var count = Service.BulkCount(Day1);
        Assert.Equal(2, count); // c and d only
        Assert.Equal(2, Service.LabelDay(Day1, "healthy", count));
        Assert.Equal(["stressed", null, "healthy", "healthy", null], new[] { "a", "b", "c", "d", "e" }.Select(Health));
        Assert.Null(Health("g"));
        Assert.Equal(("single", "bulk_day", "bulk_day"), (Source("a"), Source("c"), Source("d")));
    }

    [Fact]
    public void ADayLabelIsRefusedWhenTheCountIsStale()
    {
        var count = Service.BulkCount(Day1);
        Service.Label("a", LabelKind.Health, "healthy");
        Assert.Throws<LabelingConflictException>(() => Service.LabelDay(Day1, "healthy", count));
        Assert.Equal([null, null, null], new[] { "b", "c", "d" }.Select(Health));
    }

    [Fact]
    public void ADayLabelRejectsABadValueAndDay()
    {
        Assert.Throws<GrowCamException>(() => Service.LabelDay(Day1, "fine", 4));
        Assert.Throws<GrowCamException>(() => Service.BulkCount("whenever"));
    }
}

public sealed class UndoTests : LabelingTestBase
{
    public UndoTests()
    {
        Add("a");
        Add("b", hours: 1);
        Add("c", hours: 2);
        Start();
    }

    [Fact]
    public void UndoRestoresThePreviousLabel()
    {
        Service.Label("a", LabelKind.Health, "healthy");
        Service.Label("a", LabelKind.Health, "stressed");
        Assert.Equal(["a"], Service.Undo());
        Assert.Equal("healthy", Health("a"));
        Service.Undo();
        Assert.Null(Health("a"));
    }

    [Fact]
    public void UndoABadPhotoMark()
    {
        Service.SetUsable("a", "bad");
        Service.Undo();
        Assert.Contains("a", Ids());
    }

    [Fact]
    public void UndoingADayRemovesTheWholeBatch()
    {
        Service.Label("a", LabelKind.Health, "stressed");
        Service.LabelDay(Day1, "healthy", Service.BulkCount(Day1));
        Assert.Equal(["b", "c"], Service.Undo().Order());
        Assert.Equal(["stressed", null, null], new[] { "a", "b", "c" }.Select(Health));
    }

    [Fact]
    public void NothingToUndo() => Assert.Throws<LabelingConflictException>(() => Service.Undo());
}

public sealed class ApplyTests : LabelingTestBase
{
    public ApplyTests()
    {
        Add("a");
        Add("b", hours: 1);
        Add("c", hours: 2);
        Start();
    }

    private string All() => string.Join(" ", new[] { "a", "b", "c" }.Select(id => Health(id) ?? "-"));

    [Fact]
    public void SeveralPhotosAreOneStepAndAreMarkedAsSelected()
    {
        Service.Label("c", LabelKind.Health, "stressed");
        Assert.Equal(["a", "b", "c"], Service.Apply(["a", "b", "c"], LabelKind.Health, "healthy"));
        Assert.Equal("healthy healthy healthy", All());
        Assert.Equal("selected", Source("a"));
        Service.Undo();
        Assert.Equal("- - stressed", All());
    }

    [Fact]
    public void PhotosAlreadyAsAskedAreLeftAlone()
    {
        Service.Label("a", LabelKind.Health, "healthy");
        Assert.Equal(["b"], Service.Apply(["a", "b"], LabelKind.Health, "healthy"));
        Assert.Equal("single", Source("a"));
        Assert.Empty(Service.Apply(["a", "b"], LabelKind.Health, "healthy"));
        Assert.Empty(Service.Apply(["a"], LabelKind.OldDamage, "no"));
    }

    [Fact]
    public void ALabelCanBeTakenOffAndPutBackByUndo()
    {
        Service.Label("a", LabelKind.Health, "stressed");
        Service.Label("a", LabelKind.StressType, "heat");
        Service.Apply(["a"], LabelKind.Health, null);
        Assert.Null(Health("a"));
        Assert.Null(Service.Photo("a").StressType);
        Assert.Contains("a", Ids());
        Service.Undo();
        Assert.Equal(("stressed", "heat"), (Health("a"), Service.Photo("a").StressType));
    }

    [Fact]
    public void APhotoThatIsNoLongerStressedLosesItsCause()
    {
        Service.Label("a", LabelKind.Health, "stressed");
        Service.Label("a", LabelKind.StressType, "pest");
        Service.Label("a", LabelKind.Health, "healthy");
        Assert.Null(Service.Photo("a").StressType);
        Service.Undo();
        Assert.Equal(("stressed", "pest"), (Health("a"), Service.Photo("a").StressType));
    }

    [Fact]
    public void BadMarksOnSeveralPhotosUndoTogether()
    {
        Service.SetUsable(["a", "b"], "bad");
        Assert.Equal(["c"], Ids());
        Service.Undo();
        Assert.Equal(["a", "b", "c"], Ids());
    }

    [Fact]
    public void AnUnknownPhotoChangesNothing()
    {
        Assert.Throws<GrowCamException>(() => Service.Apply(["a", "nope"], LabelKind.Health, "healthy"));
        Assert.Null(Health("a"));
        Assert.False(Service.CanUndo);
    }
}

public sealed class CompareTests : LabelingTestBase
{
    [Fact]
    public void TheSameTimeSlotOnEarlierDays()
    {
        Add("today", Day2, 72);
        Add("d1", Day1, 72 - 24 + 1); // one hour off, still the same slot
        Add("d2", Day1, 72 - 48);
        Add("other_slot", Day1, 72 - 24 + 10); // ten hours off: not this slot
        Add("tent_two", Day1, 72 - 24, tent: "small");
        Start();
        Assert.Equal([(1, "d1"), (2, "d2")], Service.Compare("today").Select(c => (c.DaysBack, c.Photo.PhotoId)));
    }

    [Fact]
    public void NoEarlierPhotos()
    {
        Add("only");
        Start();
        Assert.Empty(Service.Compare("only"));
    }
}

public sealed class PhotoFileTests : LabelingTestBase
{
    private PhotoFiles Files => new(Data.Folder);

    [Fact]
    public void ThumbnailsAreMadeOnceAndCached()
    {
        Add("a");
        Start();
        var file = Service.Photo("a").File;
        var thumb = Files.Reduced("a", file, ViewSize.Thumb);
        Assert.Equal(Path.Combine(Data.Root, "cache", "thumbs", "a-thumb.jpg"), thumb);
        var image = RasterImage.Load(thumb);
        Assert.Equal((320, 240), (image.Width, image.Height));
        var stamp = File.GetLastWriteTimeUtc(thumb);
        Assert.Equal(thumb, Files.Reduced("a", file, ViewSize.Thumb));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(thumb));
        Assert.Equal(Path.Combine(Data.Root, "archive", "big", Day1, "a.jpg"), Files.Original(file));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(thumb)!, "*.part"));
    }

    [Fact]
    public void AFailedPhotoHasNoFile()
    {
        Add("f", status: "failed");
        Start();
        Assert.Throws<GrowCamException>(() => Files.Original(Service.Photo("f").File));
    }

    [Theory]
    [InlineData("../../secret.jpg")]
    [InlineData(@"..\..\secret.jpg")]
    [InlineData("big/../../../secret.jpg")]
    public void APathPointingOutsideTheArchiveIsRefused(string file)
    {
        File.WriteAllBytes(Path.Combine(Data.Base, "secret.jpg"), Pictures.Jpeg());
        File.WriteAllBytes(Path.Combine(Data.Root, "secret.jpg"), Pictures.Jpeg());
        Assert.Throws<GrowCamException>(() => Files.Original(file));
        Assert.Throws<GrowCamException>(() => Files.Original(Path.Combine(Data.Base, "secret.jpg")));
    }

    [Theory]
    [InlineData(4656, 3496, 320, 320, 240)]
    [InlineData(4656, 3496, 1600, 1600, 1201)]
    [InlineData(200, 100, 320, 200, 100)]
    public void SizesFitTheBoxWithoutEnlarging(int width, int height, int box, int w, int h) =>
        Assert.Equal((w, h), PhotoFiles.Fit(width, height, box));
}

public sealed class ContextTests : LabelingTestBase
{
    private sealed class FakeQuery(params string[] tables) : IRemoteQuery
    {
        public List<string> Calls { get; } = [];

        public string Query(string sql)
        {
            Calls.Add(sql);
            if (sql.Contains("sqlite_master"))
            {
                return "[" + string.Join(",", tables.Select(t => $$"""{"name":"{{t}}"}""")) + "]";
            }
            if (sql.Contains("FROM sensor_readings"))
            {
                return """[{"ts":1,"ph":6.0,"ec":900,"water_temp_f":68.0,"air_temp_f":75.0,"air_humidity":50.0}]""";
            }
            if (sql.Contains("FROM dosing_events"))
            {
                return """[{"ts":2,"pump_id":"micro","volume_ml":4.0,"grow_stage":"veg","ph_before":6.1}]""";
            }
            return """[{"ts":3,"type":"flip","tent_id":"big","data":"{}","note":""}]""";
        }
    }

    private sealed class FixedTime(DateTimeOffset now, TimeZoneInfo zone) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;

        public override TimeZoneInfo LocalTimeZone => zone;
    }

    private static readonly DateOnly Day = new(2026, 12, 2);

    private string Cache => Path.Combine(Data.Root, "cache", $"context-{Day1}.json");

    [Fact]
    public void AllSources()
    {
        var query = new FakeQuery("sensor_readings", "dosing_events", "events");
        var data = new ContextService(Data.Folder, query).Get(Day);
        Assert.Equal((1, 1, 1), (data.Sensors.Count, data.Doses.Count, data.Events!.Count));
        Assert.Equal(68.0, data.Sensors[0].WaterTempF);
        Assert.Equal("micro", data.Doses[0].PumpId);
    }

    [Fact]
    public void WithoutTheGrowTablesOnlySensorsAndDoses()
    {
        var data = new ContextService(Data.Folder, new FakeQuery("sensor_readings", "dosing_events")).Get(Day);
        Assert.Null(data.Events);
    }

    [Fact]
    public void ResultsOfOldDaysAreCachedForGood()
    {
        var query = new FakeQuery("sensor_readings");
        var later = new FixedTime(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero), TimeZoneInfo.Utc);
        var service = new ContextService(Data.Folder, query, later);
        service.Get(Day);
        var calls = query.Calls.Count;
        File.SetLastWriteTimeUtc(Cache, new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var again = service.Get(Day);
        Assert.Equal(calls, query.Calls.Count);
        Assert.Single(again.Sensors);
        Assert.Contains("\"water_temp_f\"", File.ReadAllText(Cache)); // the shape the Python tool wrote
    }

    [Fact]
    public void RecentDaysAreFetchedAgainAfterAnHour()
    {
        var query = new FakeQuery("sensor_readings");
        var now = new DateTimeOffset(2026, 12, 2, 18, 0, 0, TimeSpan.Zero);
        var service = new ContextService(Data.Folder, query, new FixedTime(now, TimeZoneInfo.Utc));
        service.Get(Day);
        var calls = query.Calls.Count;
        File.SetLastWriteTimeUtc(Cache, now.UtcDateTime.AddMinutes(-59));
        service.Get(Day);
        Assert.Equal(calls, query.Calls.Count);
        File.SetLastWriteTimeUtc(Cache, now.UtcDateTime.AddMinutes(-61));
        service.Get(Day);
        Assert.Equal(2 * calls, query.Calls.Count);
    }

    [Fact]
    public void ADayThatIsNotADateIsRefused() =>
        Assert.Throws<GrowCamException>(() => ContextService.ParseDay("1; DROP TABLE x"));

    [Fact]
    public void QueriesAreReadOnlySelectsWithNumericBounds()
    {
        var query = new FakeQuery("sensor_readings", "dosing_events", "events");
        new ContextService(Data.Folder, query).Get(Day);
        Assert.All(query.Calls, sql =>
        {
            Assert.StartsWith("SELECT ", sql);
            foreach (var word in new[] { "INSERT", "UPDATE", "DELETE", "DROP", "ALTER", ";" })
            {
                Assert.DoesNotContain(word, sql.ToUpperInvariant());
            }
        });
    }

    [Fact]
    public void TheWindowRunsFromLocalNoonForTwentyFourHours()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/Denver");
        var service = new ContextService(Data.Folder, new FakeQuery(), new FixedTime(DateTimeOffset.UnixEpoch, zone));
        var (start, end) = service.Window(Day);
        Assert.Equal(new DateTimeOffset(2026, 12, 2, 19, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(), start);
        Assert.Equal(86400, end - start);
    }

    [Theory]
    [InlineData("DELETE FROM x")]
    [InlineData("SELECT 1; DELETE FROM x")]
    [InlineData("SELECT \"$(reboot)\"")]
    [InlineData("SELECT `x`")]
    public void OnlyAPlainSelectIsSentToThePi(string sql)
    {
        var sent = 0;
        var query = new SshSqliteQuery(run: (_, _) =>
        {
            sent++;
            return new ProcessResult(0, [], "");
        });
        Assert.Throws<GrowCamException>(() => query.Query(sql));
        Assert.Equal(0, sent);
    }

    [Fact]
    public void TheQueryIsSentToSqliteReadOnly()
    {
        string[] arguments = [];
        var query = new SshSqliteQuery(run: (start, _) =>
        {
            arguments = [.. start.ArgumentList];
            return new ProcessResult(0, [], "");
        });
        Assert.Equal("", query.Query("SELECT 1"));
        Assert.Equal(["-o", "BatchMode=yes", "doser",
            "sqlite3 -readonly -json /opt/Mycodo/mycodo/databases/grow_history.db \"SELECT 1\""], arguments);
    }
}

public sealed class CompareChoiceTests : LabelingTestBase
{
    [Fact]
    public void ChosenDaysBackAreUsedInOrderAndMissingDaysSkipped()
    {
        Add("today", Day2, 24 * 40);
        Add("week", Day1, 24 * 33);
        Add("month", Day1, 24 * 10 + 1);
        Start();
        Assert.Equal([(7, "week"), (30, "month")],
            Service.Compare("today", [30, 1, 7, 30]).Select(c => (c.DaysBack, c.Photo.PhotoId)));
    }

    [Theory]
    [InlineData(1, "1 day")]
    [InlineData(3, "3 days")]
    [InlineData(7, "1 week")]
    [InlineData(14, "2 weeks")]
    [InlineData(30, "1 month")]
    [InlineData(60, "2 months")]
    [InlineData(10, "10 days")]
    public void DaysBackAreNamedInWords(int days, string words) =>
        Assert.Equal(words, GrowCam.Core.Settings.AppSettings.Describe(days));
}
