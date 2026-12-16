using System.Text.Json.Nodes;
using GrowCam.Cli;
using GrowCam.Core.Context;
using GrowCam.Core.Imaging;
using GrowCam.Core.Sync;

namespace GrowCam.Tests;

public abstract class CliTestBase : IDisposable
{
    protected CliTestBase() => Pi = new FolderRemote(Path.Combine(Data.Base, "pi-outbox"));

    protected TempData Data { get; } = new(initialize: false);
    protected FolderRemote Pi { get; }

    public void Dispose() => Data.Dispose();

    private sealed class NoRows : IRemoteQuery
    {
        public string Query(string sql) => "";
    }

    protected (int Code, string Output, string Error) Run(params string[] args) => Run(null, args);

    protected (int Code, string Output, string Error) Run(string? systemDrive, string[] args)
    {
        var output = new StringWriter { NewLine = "\n" };
        var error = new StringWriter { NewLine = "\n" };
        var environment = new CliEnvironment(systemDrive, _ => Pi, () => new NoRows());
        var code = Cli.Cli.Run(args, output, error, environment);
        return (code, output.ToString(), error.ToString());
    }

    protected (int Code, string Output, string Error) OnData(params string[] args) =>
        Run([.. args, "--root", Data.Root]);
}

public sealed class ArgumentTests : CliTestBase
{
    [Theory]
    [InlineData]
    [InlineData("frobnicate")]
    [InlineData("stats", "--nope")]
    [InlineData("stats", "--root")]
    [InlineData("stats", "extra")]
    [InlineData("stats", "--dry-run")]
    [InlineData("sync", "--expected", "many")]
    [InlineData("context")]
    [InlineData("context", "--day", "tomorrow")]
    [InlineData("sharpness")]
    [InlineData("sharpness", "--crop", "1,1,0,0", "a.png")]
    [InlineData("color-stats", "--crop", "2,2,1,1", "a.png")]
    public void BadArgumentsExitWithTwo(params string[] args)
    {
        var (code, output, error) = Run(args);
        Assert.Equal(2, code);
        Assert.Empty(output);
        Assert.Contains("usage:", error);
    }

    [Fact]
    public void HelpIsNotAnError()
    {
        var (code, output, _) = Run("--help");
        Assert.Equal(0, code);
        Assert.Contains("usage:", output);
    }

    [Fact]
    public void AMissingDriveExitsWithOneAndCreatesNothing()
    {
        var gone = Path.Combine(Data.Base, "no-drive", "grow-cam");
        foreach (var command in new[] { "init", "stats", "sync", "backup" })
        {
            var (code, _, error) = Run(command, "--root", gone);
            Assert.Equal(1, code);
            Assert.Contains("does not exist", error);
        }
        Assert.False(Directory.Exists(Path.GetDirectoryName(gone)));
    }

    [Theory]
    [InlineData("init")]
    [InlineData("ingest")]
    [InlineData("stats")]
    [InlineData("sync")]
    public void AFolderOnTheSystemDriveIsRefused(string command)
    {
        var drive = Path.GetPathRoot(Data.Root)!.TrimEnd('\\', '/');
        var (code, _, error) = Run(drive.Length > 0 ? drive : "/", [command, "--root", Data.Root]);
        Assert.Equal(1, code);
        Assert.Contains("internal disk", error);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Data.Root));
    }
}

public sealed class DatasetCommandTests : CliTestBase
{
    [Fact]
    public void InitIngestStatsBackupExport()
    {
        Assert.Equal(0, OnData("init").Code);
        Data.Add("big_a", photo: "x"u8.ToArray());

        var ingest = OnData("ingest");
        Assert.Equal((0, "added 1, updated 0, skipped 0\n"), (ingest.Code, ingest.Output.ReplaceLineEndings("\n")));
        Assert.Contains("total", OnData("stats").Output);
        Assert.Contains("backup written to", OnData("backup").Output);
        Assert.Contains("added 1, updated 0", OnData("rebuild").Output); // rebuild starts from nothing

        var export = OnData("export");
        Assert.Equal("path,label,light_day\n", export.Output);
        Assert.Contains("0 rows exported", export.Error);

        var file = Path.Combine(Data.Base, "list.csv");
        Assert.Equal(0, OnData("export", "--out", file).Code);
        Assert.Equal("path,label,light_day\n"u8.ToArray(), File.ReadAllBytes(file));
    }

    [Fact]
    public void CommandsNeedInitFirst()
    {
        var (code, _, error) = OnData("stats");
        Assert.Equal(1, code);
        Assert.Contains("growcam init", error);
    }

    [Fact]
    public void ContextPrintsJson()
    {
        OnData("init");
        var (code, output, _) = OnData("context", "--day", "2026-12-02");
        Assert.Equal(0, code);
        Assert.Equal("2026-12-02", (string)JsonNode.Parse(output)!["day"]!);
    }
}

public sealed class SyncCommandTests : CliTestBase
{
    [Fact]
    public void ADryRunListsThePlanAndChangesNothing()
    {
        Pi.AddPair("big_a");
        var (code, output, _) = OnData("sync", "--dry-run");
        Assert.Equal(0, code);
        Assert.Contains("Summary (dry run, nothing changed)", output);
        Assert.Contains("would copy big_a.jpg to", output);
        Assert.Contains("would delete big_a.jpg, big_a.json from the Pi", output);
        Assert.Contains("Gap report: no gaps", output);
        Assert.Equal(2, Pi.Names().Count);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Data.Root));
    }

    [Fact]
    public void ARealSyncReportsIngestBackupAndGaps()
    {
        Pi.AddPair("big_a");
        var (code, output, _) = OnData("sync");
        Assert.Equal(0, code);
        Assert.Contains("copied 2, verified 2, deleted from Pi 1, already archived 0, errors 0", output);
        Assert.Contains("ingest: added 1, updated 0, skipped 0", output);
        Assert.Contains("backup:", output);
        Assert.Contains("big 2026-12-02: 1 of 5 photos", output);
        Assert.Empty(Pi.Names());
    }

    [Fact]
    public void JsonOutputIsOneEventPerLine()
    {
        Pi.AddPair("big_a");
        var (code, output, _) = OnData("sync", "--json", "--no-ingest", "--expected", "1");
        Assert.Equal(0, code);
        var events = output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonNode.Parse(l)!).ToList();
        Assert.All(events.SkipLast(1), e => Assert.Equal("log", (string)e["event"]!));
        var result = events[^1];
        Assert.Equal("result", (string)result["event"]!);
        Assert.True((bool)result["ok"]!);
        Assert.Equal(1, (int)result["deleted"]!);
        Assert.Null(result["ingest"]);
        Assert.Empty(result["gaps"]!.AsArray());
    }

    [Fact]
    public void AConflictIsReportedAsAnErrorResult()
    {
        Pi.AddPair("big_a", "new"u8.ToArray());
        var folder = Path.Combine(Data.Root, "archive", "big", TempData.Day1);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "big_a.jpg"), "old");

        var (code, output, _) = OnData("sync", "--json");
        Assert.Equal(1, code);
        var result = JsonNode.Parse(output.Trim())!;
        Assert.False((bool)result["ok"]!);
        Assert.Contains("different content", (string)result["error"]!);
        Assert.Equal(2, Pi.Names().Count);

        var plain = OnData("sync");
        Assert.Equal(1, plain.Code);
        Assert.Contains("different content", plain.Error);
    }

    [Fact]
    public void AProblemLeftOnThePiExitsWithOne()
    {
        Pi.Write("big_bad.json", "{nope");
        var (code, output, _) = OnData("sync");
        Assert.Equal(1, code);
        Assert.Contains("error: big_bad.json", output);
    }
}

public sealed class ImageCommandTests : CliTestBase
{
    private string Save(string name, RasterImage image)
    {
        var path = Path.Combine(Data.Base, name);
        File.WriteAllBytes(path, Pictures.Encode(image));
        return path;
    }

    private string[] Sweep()
    {
        var scene = Pictures.Blocks(400, 300);
        return
        [
            Save("focus_0900.png", Pictures.Blur(scene, 4)),
            Save("focus_1000.png", scene),
            Save("focus_1100.png", Pictures.Blur(scene, 2)),
        ];
    }

    [Fact]
    public void EveryPhotoIsListedAndTheSharpestMarked()
    {
        var (code, output, _) = Run(["sharpness", .. Sweep()]);
        Assert.Equal(0, code);
        var lines = output.Trim().Split('\n');
        Assert.Equal(3, lines.Length);
        Assert.Contains("focus_1000.png", Assert.Single(lines, l => l.Contains("sharpest")));
    }

    [Fact]
    public void BestPrintsOnlyTheWinner()
    {
        var paths = Sweep();
        var (code, output, _) = Run(["sharpness", "--best", .. paths]);
        Assert.Equal((0, paths[1]), (code, output.Trim()));
    }

    [Fact]
    public void UnreadableFilesAreSkippedNotFatal()
    {
        var bad = Path.Combine(Data.Base, "notes.jpg");
        File.WriteAllText(bad, "not an image");
        var (code, output, error) = Run("sharpness", bad, Sweep()[1]);
        Assert.Equal(0, code);
        Assert.Contains("skipped", error);
        Assert.Contains("focus_1000.png", output);
    }

    [Fact]
    public void NothingReadableExitsWithOne()
    {
        var missing = Path.Combine(Data.Base, "missing.jpg");
        Assert.Equal(1, Run("sharpness", missing).Code);
        Assert.Equal(1, Run("color-stats", missing).Code);
    }

    [Fact]
    public void MixedSizesAreFlagged()
    {
        var small = Save("small.png", Pictures.Blocks(200, 150));
        var (_, _, error) = Run("sharpness", small, Sweep()[1]);
        Assert.Contains("different sizes", error);
    }

    [Fact]
    public void ColorStatsPrintsEachPhotoThenMeanAndSpread()
    {
        var paths = new[] { 100, 120 }
            .Select((level, i) => Save($"p{i}.png", Pictures.Flat(20, 20, (byte)level, (byte)level, (byte)level)))
            .ToArray();
        var (code, output, _) = Run(["color-stats", .. paths]);
        Assert.Equal(0, code);
        Assert.Contains("p0.png", output);
        Assert.Contains("spread", output);
        Assert.Equal(5, output.Trim().Split('\n').Length);
    }

    [Theory]
    [InlineData("sharpness", "sharpness.txt")]
    [InlineData("color-stats", "color-stats.txt")]
    public void TheTextMatchesThePythonTools(string command, string golden)
    {
        var photos = new[] { "gray.png", "color.png", "soft.png" }.Select(n => Golden.Path("images", n));
        var (code, output, _) = Run([command, .. photos]);
        Assert.Equal(0, code);
        Assert.Equal(Golden.Text(golden).ReplaceLineEndings("\n"), output.ReplaceLineEndings("\n"));
    }
}

public sealed class PlantCommandTests : CliTestBase
{
    [Fact]
    public void MeasureAndTrends()
    {
        var image = Pictures.Flat(640, 480, 120, 125, 130);
        Pictures.Paint(image, 0, 0, 160, 480, 60, 120, 40);
        var photo = Pictures.Encode(image, SkiaSharp.SKEncodedImageFormat.Jpeg, 95);
        Data.Add("big_a", photo: photo);
        Assert.Equal(0, OnData("init").Code);
        OnData("ingest");

        Assert.Equal("nothing new to measure\n", OnData("measure").Output);
        Assert.StartsWith("no plant areas yet", OnData("trends").Output);

        GrowCam.Core.Measuring.PlantAreas.Add(Data.Folder, "big_a", new GrowCam.Core.Data.BoxArea(0, 0, 640, 480));
        Assert.Equal("measured 1 photo\n", OnData("measure").Output);
        Assert.Equal("nothing new to measure\n", OnData("measure").Output);
        Assert.Equal("measured 1 photo\n", OnData("measure", "--again").Output);

        var trends = OnData("trends").Output;
        Assert.Contains("big Plant 1, areas from", trends);
        Assert.Contains($"  {TempData.Day1}     25.0%", trends);
    }
}
