using GrowCam.App.ViewModels;
using GrowCam.Core.Data;
using GrowCam.Core.Labeling;
using GrowCam.Core.Measuring;

namespace GrowCam.Tests;

public sealed class PlantScreenTests : ViewModelTestBase
{
    private static readonly BoxArea Box = new(0, 0, 320, 240);

    private static async Task Settled(MainViewModel model)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while ((model.Trends.IsMeasuring || model.Trends.IsLoading) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }
        Assert.False(model.Trends.IsMeasuring);
    }

    [Fact]
    public async Task AnAreaDrawnInAreaModeIsMeasuredAndShownInThePanel()
    {
        var model = Open();
        Assert.Empty(model.PlantLines);

        model.DrawArea(Box); // not in area mode: nothing happens
        Assert.Empty(model.Areas);

        Press(model, AppKey.Areas);
        Assert.True(model.IsEditingAreas);
        Assert.StartsWith("Plant areas:", model.PhotoHint);
        model.DrawArea(Box);
        await Settled(model);

        Assert.Equal("Plant 1", Assert.Single(model.Areas).Name);
        Assert.Equal("Plant 1: canopy 0.0% · yellow 0.0%", Assert.Single(model.PlantLines).Text);

        Press(model, AppKey.Next); // the area applies to the later photos too
        Assert.Single(model.Areas);
        Assert.True(model.IsEditingAreas);
    }

    [Fact]
    public void EscapeAndTheGridLeaveAreaMode()
    {
        var model = Open();
        Press(model, AppKey.Areas);
        Press(model, AppKey.Escape);
        Assert.False(model.IsEditingAreas);

        Press(model, AppKey.Areas, AppKey.Grid);
        Assert.False(model.IsEditingAreas);
        Press(model, AppKey.Areas); // a grid has no single photo to draw on
        Assert.False(model.IsEditingAreas);
    }

    [Fact]
    public async Task RemovingAnAreaAsksFirst()
    {
        var model = Open();
        Press(model, AppKey.Areas);
        model.DrawArea(Box);
        await Settled(model);
        var area = Assert.Single(model.Areas);

        Dialogs.Answer = false;
        model.RemoveArea(area);
        Assert.Single(model.Areas);

        Dialogs.Answer = true;
        model.RemoveArea(area);
        Assert.Empty(model.Areas);
        Assert.Empty(model.PlantLines);
    }

    [Fact]
    public async Task ANewSetStartsAtThePhotoOnScreen()
    {
        var model = Open();
        Press(model, AppKey.Areas);
        model.DrawArea(Box);
        await Settled(model);
        Press(model, AppKey.Next);
        model.NewAreaSetCommand.Execute(null);
        model.DrawArea(new BoxArea(10, 10, 50, 50));
        await Settled(model);

        Assert.Equal(new BoxArea(10, 10, 50, 50), Assert.Single(model.Areas).Area);
        Press(model, AppKey.Previous);
        Assert.Equal(Box, Assert.Single(model.Areas).Area);
    }

    [Fact]
    public async Task TheTrendsPanelListsThePlantsAndOpensAFlaggedPhoto()
    {
        var model = Open();
        Press(model, AppKey.Trends);
        await Settled(model);
        Assert.True(model.IsTrendsOpen);
        Assert.Empty(model.Trends.Plants);
        Assert.StartsWith("No plant areas yet", model.Trends.Message);

        Press(model, AppKey.Areas);
        model.DrawArea(Box);
        await Settled(model);
        await model.Trends.LoadAsync();
        var plant = Assert.Single(model.Trends.Plants);
        Assert.StartsWith("Plant 1 · tent big", plant.Title);
        Assert.Single(plant.Days);

        Press(model, AppKey.Healthy); // "a" leaves the list of photos to label
        model.OpenFlagCommand.Execute(new FlagItem("a", "", ""));
        Assert.Equal(("a", PhotoFilter.Everything, false), (model.Current!.PhotoId, model.Filter, model.IsGrid));
    }

    [Fact]
    public async Task ASyncMeasuresTheNewPhotos()
    {
        var model = Open();
        Press(model, AppKey.Areas);
        model.DrawArea(Box);
        await Settled(model);

        Pi.AddPair("big_new", Pictures.Jpeg(), ts: TempData.BaseTs + 9 * 3600);
        await model.Sync.CheckAsync();
        await model.Sync.RunAsync();

        Assert.Contains(model.Sync.Lines, l => l.Text == "Plants: measured 1 photo.");
        Assert.Equal(4, Trends.Series(Data.Folder).Single().Points.Count);
    }
}

public sealed class CompareSettingTests : ViewModelTestBase
{
    [Fact]
    public void TheSettingsWindowOffersDaysBackAndSavesTheChoice()
    {
        var model = new SettingsViewModel(new Core.Settings.AppSettings(Data.Root), systemDrive: null);
        Assert.Equal([1, 2, 3, 7], model.CompareChoices.Where(c => c.IsChecked).Select(c => c.Days));
        Assert.Contains(model.CompareChoices, c => c.Text == "1 month earlier");
        Assert.Null(model.Validate()!.CompareDays); // the default is not written out

        foreach (var choice in model.CompareChoices)
        {
            choice.IsChecked = choice.Days is 1 or 7 or 30;
        }
        var saved = model.Validate()!;
        Assert.Equal([1, 7, 30], saved.Comparisons);

        var file = Path.Combine(Data.Base, "settings.json");
        saved.Save(file);
        Assert.Equal([1, 7, 30], Core.Settings.AppSettings.Load(file).Comparisons);
    }

    [Fact]
    public void ThePhotoStripFollowsTheSetting()
    {
        Add("old", hours: 0);
        Add("week", hours: 24 * 6);
        Add("now", hours: 24 * 13, day: TempData.Day2);
        Core.Data.Dataset.Initialize(Data.Folder);
        Core.Ingest.Ingester.Ingest(Data.Folder);
        var model = new MainViewModel(Services, new Core.Settings.AppSettings(Data.Root, CompareDays: [7, 13]));
        model.Open();
        Press(model, AppKey.Next, AppKey.Next);
        Assert.Equal("now", model.Current!.PhotoId);
        Assert.Equal(["1 week earlier", "13 days earlier"], model.Comparisons.Select(c => c.Label));
    }
}
