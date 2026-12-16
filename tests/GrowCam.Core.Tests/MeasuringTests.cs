using GrowCam.Core;
using GrowCam.Core.Data;
using GrowCam.Core.Imaging;
using GrowCam.Core.Ingest;
using GrowCam.Core.Measuring;
using Microsoft.Data.Sqlite;
using SkiaSharp;

namespace GrowCam.Tests;

public sealed class PlantColorTests
{
    [Theory]
    [InlineData(60, 120, 40, PlantColors.Kind.Leaf)]     // leaf green
    [InlineData(70, 110, 60, PlantColors.Kind.Leaf)]     // pale leaf
    [InlineData(200, 190, 60, PlantColors.Kind.Yellow)]  // yellowed leaf
    [InlineData(115, 95, 78, PlantColors.Kind.Other)]    // cardboard
    [InlineData(120, 125, 130, PlantColors.Kind.Other)]  // silver wall
    [InlineData(40, 82, 74, PlantColors.Kind.Other)]     // green-blue support stake
    [InlineData(20, 30, 20, PlantColors.Kind.Other)]     // shadow
    [InlineData(0, 0, 0, PlantColors.Kind.Other)]
    public void PixelsAreSortedByColor(int r, int g, int b, PlantColors.Kind expected) =>
        Assert.Equal(expected, PlantColors.Classify((byte)r, (byte)g, (byte)b));

    private static RasterImage Scene()
    {
        var image = Pictures.Flat(100, 100, 120, 125, 130);
        Pictures.Paint(image, 0, 0, 50, 20, 60, 120, 40);   // 1000 leaf pixels
        Pictures.Paint(image, 60, 60, 10, 10, 200, 190, 60); // 100 yellow pixels
        return image;
    }

    [Fact]
    public void CanopyIsTheShareOfLeafAndYellowIsTheShareOfTheLeaf()
    {
        var measure = PlantColors.Measure(Scene(), new BoxArea(0, 0, 100, 100), 100);
        Assert.Equal(0.11, measure.Canopy, 6);
        Assert.Equal(100.0 / 1100, measure.Yellow, 6);
    }

    [Fact]
    public void AnAreaOfTheFullPhotoIsScaledToAReducedCopy()
    {
        var measure = PlantColors.Measure(Scene(), new BoxArea(0, 0, 200, 80), fullWidth: 200);
        Assert.Equal(1000.0 / 4000, measure.Canopy, 6);
        Assert.Equal(0, measure.Yellow);
    }

    [Fact]
    public void AnAreaWithNoLeafMeasuresZero()
    {
        var measure = PlantColors.Measure(Scene(), new BoxArea(80, 80, 20, 20), 100);
        Assert.Equal((0.0, 0.0), (measure.Canopy, measure.Yellow));
    }
}

public sealed class PlantAreaTests : IDisposable
{
    private readonly TempData _data = new();

    public void Dispose() => _data.Dispose();

    private static readonly BoxArea Box = new(0, 0, 100, 100);

    private void Three()
    {
        for (var i = 0; i < 3; i++)
        {
            _data.Add(((char)('a' + i)).ToString(), ts: TempData.BaseTs + i * 3600, photo: Pictures.Jpeg());
        }
        Ingester.Ingest(_data.Folder);
    }

    private IReadOnlyList<string> Names(string photo) => [.. PlantAreas.Of(_data.Folder, photo).Select(a => a.Name)];

    [Fact]
    public void AreasApplyFromThePhotoTheyWereDrawnOnUntilTheNextSet()
    {
        Three();
        PlantAreas.Add(_data.Folder, "b", Box);
        PlantAreas.Add(_data.Folder, "c", Box);
        Assert.Empty(Names("a"));
        Assert.Equal(["Plant 1", "Plant 2"], Names("b"));
        Assert.Equal(["Plant 1", "Plant 2"], Names("c"));

        PlantAreas.Add(_data.Folder, "c", Box, newSet: true);
        Assert.Equal(["Plant 1", "Plant 2"], Names("b"));
        Assert.Equal(["Plant 1"], Names("c"));
    }

    [Fact]
    public void DrawingOnAnOlderPhotoStartsASetThatEndsWhereTheNextBegins()
    {
        Three();
        PlantAreas.Add(_data.Folder, "c", Box);
        PlantAreas.Add(_data.Folder, "a", Box);
        Assert.Equal(["Plant 1"], Names("a"));
        Assert.Equal(["Plant 1"], Names("b"));
        Assert.NotEqual(PlantAreas.Of(_data.Folder, "b")[0].Id, PlantAreas.Of(_data.Folder, "c")[0].Id);
    }

    [Fact]
    public void ARemovedNameIsUsedAgain()
    {
        Three();
        var first = PlantAreas.Add(_data.Folder, "a", Box);
        PlantAreas.Add(_data.Folder, "a", Box);
        PlantAreas.Remove(_data.Folder, first.Id);
        Assert.Equal("Plant 1", PlantAreas.Add(_data.Folder, "a", Box).Name);
    }

    [Fact]
    public void AnEmptyAreaIsRefused()
    {
        Three();
        Assert.Throws<GrowCamException>(() => PlantAreas.Add(_data.Folder, "a", new BoxArea(0, 0, 0, 10)));
    }
}

public sealed class MeasurerTests : IDisposable
{
    private readonly TempData _data = new();

    public void Dispose() => _data.Dispose();

    // A gray scene with a leaf-green block over the left quarter.
    private static byte[] Photo(int leafWidth = 160)
    {
        var image = Pictures.Flat(640, 480, 120, 125, 130);
        Pictures.Paint(image, 0, 0, leafWidth, 480, 60, 120, 40);
        return Pictures.Encode(image, SKEncodedImageFormat.Jpeg, 95);
    }

    private void Photos()
    {
        _data.Add("a", ts: TempData.BaseTs, photo: Photo());
        _data.Add("b", ts: TempData.BaseTs + 3600, photo: Photo(320));
        _data.Add("dark", ts: TempData.BaseTs + 7200, lightSeen: 0, photo: Photo());
        _data.Add("bad", ts: TempData.BaseTs + 9000, photo: Photo());
        Ingester.Ingest(_data.Folder);
        using var dataset = _data.Open();
        dataset.Photos.SetUsable("bad", "bad");
    }

    private Measurement? Stored(string photo)
    {
        using var dataset = _data.Open();
        return dataset.Measurements.Of(photo).SingleOrDefault();
    }

    [Fact]
    public void PhotosAreMeasuredOnceAndDarkOrBadOnesAreSkipped()
    {
        Photos();
        Assert.Equal("nothing new to measure", Measurer.Run(_data.Folder).Summary);

        // The area is in pixels of the full photo, which the record says is 4656 wide, but the
        // photo file decides: here it is 640.
        PlantAreas.Add(_data.Folder, "a", new BoxArea(0, 0, 640, 480));
        Assert.Equal(2, Measurer.Pending(_data.Folder));
        var result = Measurer.Run(_data.Folder);
        Assert.Equal((2, 2), (result.Photos, result.Values));
        Assert.Equal(0.25, Stored("a")!.Canopy, 2);
        Assert.Equal(0.50, Stored("b")!.Canopy, 2);
        Assert.Null(Stored("dark"));
        Assert.Null(Stored("bad"));

        Assert.Equal(0, Measurer.Run(_data.Folder).Photos);
        Assert.Equal(2, Measurer.Run(_data.Folder, again: true).Photos);
    }

    [Fact]
    public void AnUnreadablePhotoIsReportedAndTheRestMeasured()
    {
        _data.Add("a", ts: TempData.BaseTs, photo: Photo());
        _data.Add("broken", ts: TempData.BaseTs + 3600, photo: "not a jpeg"u8.ToArray());
        Ingester.Ingest(_data.Folder);
        PlantAreas.Add(_data.Folder, "a", new BoxArea(0, 0, 640, 480));

        var result = Measurer.Run(_data.Folder);
        Assert.Equal(1, result.Photos);
        Assert.Contains("broken", Assert.Single(result.Problems));
    }

    [Fact]
    public void RemovingAnAreaRemovesItsMeasurementsAndARebuildDropsOrphans()
    {
        Photos();
        var area = PlantAreas.Add(_data.Folder, "a", new BoxArea(0, 0, 640, 480));
        Measurer.Run(_data.Folder);
        PlantAreas.Remove(_data.Folder, area.Id);
        Assert.Null(Stored("a"));

        PlantAreas.Add(_data.Folder, "a", new BoxArea(0, 0, 640, 480));
        Measurer.Run(_data.Folder);
        File.Delete(Path.Combine(_data.Root, "archive", "big", TempData.Day1, "b.json"));
        Ingester.Rebuild(_data.Folder);
        Assert.NotNull(Stored("a"));
        using var connection = new SqliteConnection($"Data Source={_data.Folder.DatabasePath};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM measurements WHERE photo_id = 'b'";
        Assert.Equal(0L, (long)command.ExecuteScalar()!);
    }
}

public sealed class TrendTests
{
    private const string Day0 = "2026-12-10";

    // A photo at the given hour (UTC) of light day Day0 + day.
    private static MeasuredPhoto Row(int day, int hour, double canopy, double yellow = 0.005)
    {
        var date = DateOnly.Parse(Day0, System.Globalization.CultureInfo.InvariantCulture).AddDays(day);
        var ts = new DateTimeOffset(date.ToDateTime(new TimeOnly(hour, 0)), TimeSpan.Zero).ToUnixTimeSeconds();
        var id = $"p{day}-{hour}";
        return new MeasuredPhoto(new Measurement(id, 1, canopy, yellow, 1, 0), ts,
            date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
    }

    private static IReadOnlyList<TrendPoint> Analyze(params MeasuredPhoto[] rows) =>
        Trends.Analyze(rows, TimeZoneInfo.Utc);

    [Fact]
    public void SteadyGrowthIsNotFlagged()
    {
        var points = Analyze(Row(0, 20, 0.10), Row(1, 20, 0.12), Row(2, 20, 0.14), Row(3, 20, 0.16), Row(4, 20, 0.18));
        Assert.All(points, p => Assert.Empty(p.Flags));
    }

    [Fact]
    public void ACanopyBelowItsLastDaysIsFlaggedAsShrinking()
    {
        var points = Analyze(Row(0, 20, 0.10), Row(1, 20, 0.12), Row(2, 20, 0.14), Row(3, 20, 0.16), Row(4, 20, 0.11));
        Assert.Equal("canopy 21% smaller than its last 3 days", Assert.Single(points[^1].Flags));
    }

    [Fact]
    public void NoGrowthOverThreeDaysIsFlagged()
    {
        var points = Analyze(Row(0, 20, 0.20), Row(1, 20, 0.205), Row(2, 20, 0.20), Row(3, 20, 0.201));
        Assert.Equal("no growth in 3 days", Assert.Single(points[^1].Flags));
        Assert.All(points.Take(3), p => Assert.Empty(p.Flags));
    }

    [Fact]
    public void AFullAreaIsNotFlaggedForNotGrowing()
    {
        var points = Analyze(Row(0, 20, 0.7), Row(1, 20, 0.7), Row(2, 20, 0.7), Row(3, 20, 0.7));
        Assert.Empty(points[^1].Flags);
    }

    [Fact]
    public void RisingYellowIsFlagged()
    {
        var points = Analyze(Row(0, 20, 0.2, 0.004), Row(1, 20, 0.22, 0.006), Row(2, 20, 0.24, 0.05));
        Assert.Equal("yellowing up to 5.0% from about 0.5%", Assert.Single(points[^1].Flags));
    }

    [Fact]
    public void OnlyTheSameTimeOfDayIsCompared()
    {
        // Leaves droop at night and lift by day: a smaller canopy at another hour is no sign.
        var points = Analyze(Row(0, 20, 0.30), Row(1, 20, 0.32), Row(2, 20, 0.34), Row(2, 8, 0.15));
        Assert.All(points, p => Assert.Empty(p.Flags));
    }

    [Fact]
    public void SlotsMatchAcrossMidnight()
    {
        var points = Analyze(Row(0, 23, 0.30), Row(1, 23, 0.32), Row(3, 0, 0.10));
        Assert.Contains(points[^1].Flags, f => f.StartsWith("canopy", StringComparison.Ordinal));
    }

    [Fact]
    public void DailyValuesAreMediansAndCarryFlags()
    {
        var points = Analyze(Row(0, 20, 0.10), Row(0, 23, 0.20), Row(0, 2, 0.30),
            Row(1, 20, 0.12), Row(2, 20, 0.14), Row(3, 20, 0.05));
        var days = Trends.Daily(points);
        Assert.Equal(4, days.Count);
        Assert.Equal(0.20, days[0].Canopy, 6);
        Assert.Equal([false, false, false, true], days.Select(d => d.Flagged));
    }
}

public sealed class MeasuringUpgradeTests : IDisposable
{
    private readonly TempData _data = new();

    public void Dispose() => _data.Dispose();

    private static long Scalar(string path, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (long)command.ExecuteScalar()!;
    }

    [Fact]
    public void AVersionTwoDatabaseKeepsItsBoxesAndGainsThePlantTables()
    {
        _data.Add("a", photo: Pictures.Jpeg());
        Ingester.Ingest(_data.Folder);
        new Core.Labeling.LabelingService(_data.Folder).AddBox("a", BoxKind.Stressed, new BoxArea(1, 2, 3, 4));
        using (var connection = new SqliteConnection($"Data Source={_data.Folder.DatabasePath};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE measurements; DROP TABLE plant_areas; PRAGMA user_version = 2";
            command.ExecuteNonQuery();
        }

        Dataset.Initialize(_data.Folder);

        var copy = Path.Combine(_data.Folder.Backups, "before-upgrade-from-v2.db");
        Assert.Equal(2, Scalar(copy, "PRAGMA user_version"));
        Assert.Equal(1, Scalar(_data.Folder.DatabasePath, "SELECT COUNT(*) FROM boxes"));
        Assert.Equal(0, Scalar(_data.Folder.DatabasePath, "SELECT COUNT(*) FROM plant_areas"));
        Assert.Equal(3, Scalar(_data.Folder.DatabasePath, "PRAGMA user_version"));
    }
}
