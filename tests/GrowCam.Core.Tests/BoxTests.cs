using GrowCam.Core;
using GrowCam.Core.Data;
using GrowCam.Core.Ingest;
using GrowCam.Core.Labeling;
using Microsoft.Data.Sqlite;

namespace GrowCam.Tests;

public sealed class BoxTests : LabelingTestBase
{
    private static readonly BoxArea Area = new(10, 20, 30, 40);

    private LabelingService One()
    {
        Add("a");
        return Start();
    }

    private IReadOnlyList<BoxKind> Kinds() => [.. Service.Photo("a").Boxes.Select(b => b.Kind)];

    [Fact]
    public void AStressBoxMarksThePhotoStressedAndUndoTakesBackBoth()
    {
        One();
        var view = Service.AddBox("a", BoxKind.Stressed, Area);
        Assert.Equal(("stressed", false), (view.Health, view.OldDamage));
        Assert.Equal(Area, Assert.Single(view.Boxes).Area);

        Service.Undo();
        Assert.Null(Health("a"));
        Assert.Empty(Kinds());
    }

    [Fact]
    public void AnOldDamageBoxMarksOldDamageAndLeavesHealthAlone()
    {
        One();
        Service.Label("a", LabelKind.Health, "healthy");
        var view = Service.AddBox("a", BoxKind.OldDamage, Area);
        Assert.Equal(("healthy", true), (view.Health, view.OldDamage));
        Assert.Equal([BoxKind.OldDamage], Kinds());
    }

    [Fact]
    public void APhotoNoLongerStressedLosesOnlyItsStressBoxes()
    {
        One();
        Service.AddBox("a", BoxKind.Stressed, Area);
        Service.AddBox("a", BoxKind.OldDamage, Area);
        Service.Label("a", LabelKind.Health, "healthy");
        Assert.Equal([BoxKind.OldDamage], Kinds());

        Service.Undo();
        Assert.Equal("stressed", Health("a"));
        Assert.Equal([BoxKind.Stressed, BoxKind.OldDamage], Kinds());
    }

    [Fact]
    public void TakingOffTheOldDamageMarkRemovesItsBoxes()
    {
        One();
        Service.AddBox("a", BoxKind.OldDamage, Area);
        Service.Label("a", LabelKind.OldDamage, "no");
        Assert.Empty(Kinds());
        Service.Undo();
        Assert.Equal([BoxKind.OldDamage], Kinds());
    }

    [Fact]
    public void OneBoxCanBeRemovedAndPutBack()
    {
        One();
        var first = Service.AddBox("a", BoxKind.Stressed, Area).Boxes[0];
        Service.AddBox("a", BoxKind.Stressed, Area with { X = 100 });

        var view = Service.RemoveBox("a", first.Id);
        Assert.Equal(100, Assert.Single(view.Boxes).Area.X);
        Assert.Equal("stressed", view.Health);

        Service.Undo();
        Assert.Equal(first, Service.Photo("a").Boxes[0]);
    }

    [Fact]
    public void ABoxWithoutSizeIsRefusedAndNothingIsLabeled()
    {
        One();
        Assert.Throws<GrowCamException>(() => Service.AddBox("a", BoxKind.Stressed, new BoxArea(1, 1, 0, 5)));
        Assert.Null(Health("a"));
        Assert.False(Service.CanUndo);
    }

    [Fact]
    public void RebuildKeepsBoxes()
    {
        One();
        Service.AddBox("a", BoxKind.Stressed, Area);
        Ingester.Rebuild(Data.Folder);
        Assert.Equal([BoxKind.Stressed], Kinds());
    }
}

public sealed class UpgradeTests : IDisposable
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

    private void Execute(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={_data.Folder.DatabasePath};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    // Version 1 was the same database without the boxes table.
    private void MakeVersionOne()
    {
        _data.Add("a", photo: Pictures.Jpeg());
        Ingester.Ingest(_data.Folder);
        new LabelingService(_data.Folder).Label("a", LabelKind.Health, "healthy");
        Execute("DROP TABLE boxes; PRAGMA user_version = 1");
    }

    [Fact]
    public void AnOlderDatabaseIsBackedUpThenUpgradedWithItsLabels()
    {
        MakeVersionOne();
        var refused = Assert.Throws<GrowCamException>(() => _data.Open());
        Assert.Contains("upgrade", refused.Message);

        Dataset.Initialize(_data.Folder);

        Assert.Equal("healthy", new LabelingService(_data.Folder).Photo("a").Health);
        var copy = Path.Combine(_data.Folder.Backups, "before-upgrade-from-v1.db");
        Assert.Equal(1, Scalar(copy, "PRAGMA user_version"));
        Assert.Equal(1, Scalar(copy, "SELECT COUNT(*) FROM labels"));
        Assert.Equal(Schema.Version, Scalar(_data.Folder.DatabasePath, "PRAGMA user_version"));
    }

    [Fact]
    public void ANewerDatabaseIsLeftAlone()
    {
        Execute("PRAGMA user_version = 99");
        Assert.Throws<GrowCamException>(() => Dataset.Initialize(_data.Folder));
        Assert.Equal(99, Scalar(_data.Folder.DatabasePath, "PRAGMA user_version"));
    }
}
