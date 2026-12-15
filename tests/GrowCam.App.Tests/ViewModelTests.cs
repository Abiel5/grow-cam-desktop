using System.Windows.Input;
using GrowCam.App.ViewModels;
using GrowCam.Core.Context;
using GrowCam.Core.Labeling;
using GrowCam.Core.Settings;

namespace GrowCam.Tests;

public sealed class Answers : IDialogs
{
    public bool Answer { get; set; } = true;
    public List<string> Asked { get; } = [];

    public bool Confirm(string message)
    {
        Asked.Add(message);
        return Answer;
    }
}

public sealed class NoRows : IRemoteQuery
{
    public string Query(string sql) => "";
}

public abstract class ViewModelTestBase : IDisposable
{
    protected ViewModelTestBase()
    {
        Pi = new FolderRemote(Path.Combine(Data.Base, "pi-outbox"));
        Services = new AppServices(() => Pi, () => new NoRows(), Dialogs, SystemDrive: null, action => action());
    }

    protected TempData Data { get; } = new(initialize: false);
    protected FolderRemote Pi { get; }
    protected Answers Dialogs { get; } = new();
    protected AppServices Services { get; }

    public void Dispose() => Data.Dispose();

    protected void Add(string id, double hours = 0, string day = TempData.Day1, int lightSeen = 1) =>
        Data.Add(id, lightDay: day, ts: TempData.BaseTs + hours * 3600, lightSeen: lightSeen, photo: Pictures.Jpeg());

    /// <summary>Three photos of one day, already in the dataset, with the screen open.</summary>
    protected MainViewModel Open(params string[] ids)
    {
        ids = ids.Length > 0 ? ids : ["a", "b", "c"];
        for (var i = 0; i < ids.Length; i++)
        {
            Add(ids[i], i);
        }
        Core.Data.Dataset.Initialize(Data.Folder);
        Core.Ingest.Ingester.Ingest(Data.Folder);
        var model = new MainViewModel(Services, new AppSettings(Data.Root, Path.Combine(Data.Base, "guide.md")));
        model.Open();
        return model;
    }

    protected static void Press(MainViewModel model, params AppKey[] keys)
    {
        foreach (var key in keys)
        {
            model.HandleKey(key);
        }
    }

    protected PhotoView Stored(string id) => new LabelingService(Data.Folder).Photo(id);
}

public sealed class LabelingScreenTests : ViewModelTestBase
{
    [Fact]
    public void HealthyAndUnsureLabelAndAdvance()
    {
        var model = Open();
        Assert.Equal(("a", "1 of 3", 3, 0), (model.Current!.PhotoId, model.PositionText, model.Left, model.Done));
        Press(model, AppKey.Healthy);
        Assert.Equal(("b", "1 of 2", 2, 1), (model.Current.PhotoId, model.PositionText, model.Left, model.Done));
        Press(model, AppKey.Unsure);
        Assert.Equal(("c", 1), (model.Current.PhotoId, model.Left));
        Assert.Equal(("healthy", "unsure"), (Stored("a").Health, Stored("b").Health));
        Assert.Equal(["c"], model.Photos.Select(p => p.PhotoId));
    }

    [Fact]
    public void StressedWaitsForATypeThenAdvances()
    {
        var model = Open();
        Press(model, AppKey.Stressed);
        Assert.Equal("a", model.Current!.PhotoId);
        Assert.Contains("1 nutrient", model.Toast!.Text);
        Press(model, AppKey.Type2);
        Assert.Equal("b", model.Current.PhotoId);
        Assert.Equal(("stressed", "light"), (Stored("a").Health, Stored("a").StressType));
    }

    [Fact]
    public void ATypeWithoutStressedOrAfterMovingOnDoesNothing()
    {
        var model = Open();
        Press(model, AppKey.Type1);
        Press(model, AppKey.Stressed, AppKey.Next, AppKey.Type1);
        Assert.Null(Stored("a").StressType);
        Assert.Null(Stored("b").StressType);
        Assert.Equal("b", model.Current!.PhotoId);
    }

    [Fact]
    public void ABadPhotoMovesToTheLabeledBucketAndCanBeTakenBack()
    {
        var model = Open();
        Press(model, AppKey.Bad);
        Assert.Equal(("b", 2), (model.Current!.PhotoId, model.Left));

        model.Filter = PhotoFilter.Labeled;
        Assert.Equal(("a", true), (model.Current!.PhotoId, model.BadOption.State));
        Press(model, AppKey.Bad); // a second press removes the mark
        Assert.Equal((false, 3), (model.Current.IsBad, model.Left));
        model.Filter = PhotoFilter.NeedsLabel;
        Assert.Equal(3, model.Photos.Count);
    }

    [Fact]
    public void OldDamageTogglesAndANoteIsSaved()
    {
        var model = Open();
        Press(model, AppKey.OldDamage);
        Assert.True(Stored("a").OldDamage);
        Press(model, AppKey.OldDamage);
        Assert.False(Stored("a").OldDamage);

        Press(model, AppKey.Note);
        Assert.True(model.IsEditingNote);
        model.NoteText = "  tip burn  ";
        model.SaveNote();
        Assert.False(model.IsEditingNote);
        Assert.Equal("tip burn", Stored("a").Note);
        Assert.Equal("tip burn", model.NoteText);
    }

    [Fact]
    public void AnEmptyNoteIsNotSavedAndEscapeDropsWhatWasTyped()
    {
        var model = Open();
        Press(model, AppKey.Note);
        model.SaveNote();
        Assert.False(model.IsEditingNote);
        Assert.Null(Stored("a").Note);

        Press(model, AppKey.Note);
        model.NoteText = "never mind";
        Press(model, AppKey.Escape);
        Assert.False(model.IsEditingNote);
        Assert.Equal("", model.NoteText);
        Press(model, AppKey.Next);
        Assert.Null(Stored("a").Note);
    }

    [Fact]
    public void MovingStopsAtTheEnds()
    {
        var model = Open();
        Press(model, AppKey.Previous);
        Assert.Equal(0, model.Index);
        Press(model, AppKey.Next, AppKey.Next, AppKey.Next);
        Assert.Equal(2, model.Index);
        Assert.Equal("last photo in this list", model.Toast!.Text);
    }

    [Fact]
    public void UndoGoesBackToThePhotoItChanged()
    {
        var model = Open();
        Press(model, AppKey.Healthy, AppKey.Healthy, AppKey.Undo);
        Assert.Equal("b", model.Current!.PhotoId);
        Assert.Null(Stored("b").Health);
        Assert.Equal("undone", model.Toast!.Text);
        Press(model, AppKey.Undo, AppKey.Undo);
        Assert.Equal("nothing to undo", model.Toast!.Text);
    }

    [Fact]
    public void LabelingTheDayNeedsAChosenLabelAndAConfirmation()
    {
        var model = Open();
        Press(model, AppKey.LabelDay);
        Assert.Contains("choose healthy, stressed or unsure first", model.Toast!.Text);
        Assert.Empty(Dialogs.Asked);

        Press(model, AppKey.Healthy);
        Dialogs.Answer = false;
        Press(model, AppKey.LabelDay);
        Assert.Contains("Label 2 unlabeled photo(s)", Assert.Single(Dialogs.Asked));
        Assert.Null(Stored("b").Health);

        Dialogs.Answer = true;
        Press(model, AppKey.LabelDay);
        Assert.Equal(("healthy", "healthy", 0), (Stored("b").Health, Stored("c").Health, model.Left));

        Press(model, AppKey.Undo);
        Assert.Null(Stored("c").Health);
        Assert.Equal("healthy", Stored("a").Health);
    }

    [Fact]
    public void FiltersAndDaysChooseTheList()
    {
        Add("dark", 30, TempData.Day2, lightSeen: 0);
        var model = Open();
        Press(model, AppKey.Healthy);

        model.Filter = PhotoFilter.Everything;
        Assert.Equal(4, model.Photos.Count);
        model.Filter = PhotoFilter.LikelyDark;
        Assert.Equal("dark", Assert.Single(model.Photos).PhotoId);
        model.Filter = PhotoFilter.NeedsLabel;
        model.SelectedDay = model.Days.Single(d => d.Day == TempData.Day2);
        Assert.Equal(("dark", 1), (Assert.Single(model.Photos).PhotoId, model.Left));
        Assert.Contains("(2 to label)", model.Days.Single(d => d.Day == TempData.Day1).Label);
    }

    [Fact]
    public void TheChosenDaySurvivesLabeling()
    {
        var model = Open();
        model.SelectedDay = model.Days.Single(d => d.Day == TempData.Day1);
        Press(model, AppKey.Healthy);
        Assert.Equal(TempData.Day1, model.SelectedDay!.Day);
        Assert.Contains("(2 to label)", model.SelectedDay.Label);
    }

    [Fact]
    public void TheGridOpensAPhoto()
    {
        var model = Open();
        Press(model, AppKey.Grid);
        model.GridColumns = 2;
        Assert.Equal([2, 1], model.GridRows.Select(row => row.Length));
        model.OpenPhoto(model.Photos[2]);
        Assert.False(model.IsGrid);
        Assert.Equal("c", model.Current!.PhotoId);
    }

    [Fact]
    public void ComparisonsAreOfferedAndEscapeClosesTheView()
    {
        Add("yesterday", -24, "2026-12-01");
        var model = Open();
        model.SelectedDay = model.Days.Single(d => d.Day == TempData.Day1);
        var item = Assert.Single(model.Comparisons);
        Assert.Equal(("1 day earlier", "yesterday"), (item.Label, item.Photo.PhotoId));
        model.CompareCommand.Execute(item);
        Assert.True(model.IsComparing);
        Press(model, AppKey.Escape);
        Assert.False(model.IsComparing);
    }

    [Fact]
    public void PanelsToggleAndTheGuideIsRead()
    {
        File.WriteAllText(Path.Combine(Data.Base, "guide.md"), "# Guide\n\n- one `H`\n  more\n");
        var model = Open();
        Press(model, AppKey.Guide);
        Assert.True(model.IsGuideOpen);
        Assert.Equal([new GuideBlock(GuideKind.Title, "Guide"), new GuideBlock(GuideKind.Bullet, "one H more")],
            model.GuideBlocks);
        Press(model, AppKey.Context);
        Assert.True(model.IsContextOpen);
        Press(model, AppKey.Context);
        Assert.False(model.IsPanelOpen);
    }

    [Fact]
    public void AMissingGuideSaysWhereItLooked()
    {
        var model = Open();
        Press(model, AppKey.Guide);
        Assert.Contains("guide.md", Assert.Single(model.GuideBlocks).Text);
    }

    [Fact]
    public void AnEmptyDatasetSaysHowToGetPhotos()
    {
        var model = new MainViewModel(Services, new AppSettings(Data.Root));
        model.Open();
        Assert.Null(model.Problem);
        Assert.Contains("Press Y", model.EmptyText);
        Press(model, AppKey.Healthy, AppKey.Next, AppKey.Bad, AppKey.LabelDay);
        Assert.Null(model.Current);
    }

    [Fact]
    public void AMissingDriveIsShownAndNothingIsCreated()
    {
        var gone = Path.Combine(Data.Base, "no-drive", "grow-cam");
        var model = new MainViewModel(Services, new AppSettings(gone));
        model.Open();
        Assert.Contains("does not exist", model.Problem);
        Press(model, AppKey.Healthy, AppKey.Sync);
        Assert.False(model.IsSyncOpen);
        Assert.False(Directory.Exists(Path.GetDirectoryName(gone)));
    }

    [Fact]
    public void TheSystemDriveIsRefused()
    {
        var drive = Path.GetPathRoot(Data.Root)!.TrimEnd('\\');
        var model = new MainViewModel(Services with { SystemDrive = drive }, new AppSettings(Data.Root));
        model.Open();
        Assert.Contains("internal disk", model.Problem);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Data.Root));
    }
}

public sealed class CheckBoxTests : ViewModelTestBase
{
    private static void Tick(OptionItem option) => option.ToggleCommand.Execute(null);

    private static OptionItem Health(MainViewModel model, string value) =>
        model.HealthOptions.Single(o => o.Value == value);

    private static OptionItem Cause(MainViewModel model, string value) =>
        model.CauseOptions.Single(o => o.Value == value);

    [Fact]
    public void TickingHealthyMovesThePhotoOutAtOnce()
    {
        var model = Open();
        Tick(Health(model, "healthy"));
        Assert.Equal("healthy", Stored("a").Health);
        Assert.Equal(("b", 2, 1), (model.Current!.PhotoId, model.Left, model.Done));
        Assert.False(Health(model, "healthy").State); // the boxes now show the next photo
        Assert.Equal("moved to Labeled", model.Toast!.Text);
    }

    [Fact]
    public void AStressedPhotoWaitsForItsCause()
    {
        var model = Open();
        Tick(Health(model, "stressed"));
        Assert.Equal("a", model.Current!.PhotoId);
        Assert.Contains("press Next", model.PanelHint);
        Tick(Cause(model, "heat"));
        Assert.Equal(("stressed", "heat"), (Stored("a").Health, Stored("a").StressType));
        Assert.Equal("b", model.Current.PhotoId);
    }

    [Fact]
    public void AStressedPhotoWithoutACauseLeavesOnNext()
    {
        var model = Open();
        Tick(Health(model, "stressed"));
        model.NextCommand.Execute(null);
        Assert.Equal(["b", "c"], model.Photos.Select(p => p.PhotoId));
        Assert.Equal("b", model.Current!.PhotoId);
    }

    [Fact]
    public void TheLabeledBucketShowsWhatWasDoneAndUntickingSendsItBack()
    {
        var model = Open();
        Tick(Health(model, "healthy"));
        model.ShowCommand.Execute(PhotoFilter.Labeled);
        Assert.Equal("a", Assert.Single(model.Photos).PhotoId);
        model.OpenPhoto(model.Photos[0]);
        Assert.True(Health(model, "healthy").State);

        Tick(Health(model, "unsure")); // changing the label keeps it here
        Assert.Equal(("a", true), (model.Current!.PhotoId, Health(model, "unsure").State));

        Tick(Health(model, "unsure"));
        Assert.Null(Stored("a").Health);
        Assert.Equal(3, model.Left);
        model.ShowCommand.Execute(PhotoFilter.NeedsLabel);
        Assert.Equal(["a", "b", "c"], model.Photos.Select(p => p.PhotoId));
    }

    [Fact]
    public void TheLabeledButtonOpensAGridNewestFirst()
    {
        var model = Open();
        Press(model, AppKey.Healthy, AppKey.Healthy, AppKey.Healthy);
        model.ShowCommand.Execute(PhotoFilter.Labeled);
        Assert.True(model.IsGrid);
        Assert.Equal(["c", "b", "a"], model.Photos.Select(p => p.PhotoId));
        Assert.StartsWith("Labeled, newest first", model.HeaderTitle);

        // Open one, change it, and go back.
        model.OpenPhoto(model.Photos[1]);
        Assert.Equal(("b", false), (model.Current!.PhotoId, model.IsGrid));
        Tick(Health(model, "unsure"));
        Press(model, AppKey.Escape);
        Assert.True(model.IsGrid);
        Assert.Equal("unsure", Stored("b").Health);

        // Pressing the button again from an opened photo also returns to the grid.
        model.OpenPhoto(model.Photos[0]);
        model.ShowCommand.Execute(PhotoFilter.Labeled);
        Assert.True(model.IsGrid);

        model.ShowCommand.Execute(PhotoFilter.NeedsLabel);
        Assert.False(model.IsGrid);
    }

    [Fact]
    public void UndoKeepsTheLabeledListNewestFirst()
    {
        var model = Open();
        Press(model, AppKey.Healthy, AppKey.Healthy, AppKey.Healthy);
        model.ShowCommand.Execute(PhotoFilter.Labeled);
        model.ToggleSelect(model.Photos[1]);
        Tick(Health(model, "healthy")); // takes the label off
        Press(model, AppKey.Escape);    // and it leaves the list
        Assert.Equal(["c", "a"], model.Photos.Select(p => p.PhotoId));
        Press(model, AppKey.Undo);
        Assert.Equal(["c", "b", "a"], model.Photos.Select(p => p.PhotoId));
    }

    [Fact]
    public void InTheEverythingViewNothingMoves()
    {
        var model = Open();
        model.Filter = PhotoFilter.Everything;
        Tick(Health(model, "healthy"));
        Assert.Equal(("a", 3), (model.Current!.PhotoId, model.Photos.Count));
        Assert.True(Health(model, "healthy").State);
        Tick(Health(model, "unsure")); // one health label at a time
        Assert.False(Health(model, "healthy").State);
        Assert.True(Health(model, "unsure").State);
    }

    [Fact]
    public void WhenEverythingIsLabeledTheScreenSaysSo()
    {
        var model = Open("a");
        Tick(Health(model, "healthy"));
        Assert.Null(model.Current);
        Assert.Contains("All caught up", model.EmptyText);
        model.Filter = PhotoFilter.Labeled;
        Assert.Equal("a", model.Current!.PhotoId);
    }

    [Fact]
    public void CausesAreForStressedPhotosOnly()
    {
        var model = Open();
        model.Filter = PhotoFilter.Everything;
        Assert.All(model.CauseOptions, o => Assert.False(o.IsEnabled));
        Tick(Health(model, "stressed"));
        Assert.All(model.CauseOptions, o => Assert.True(o.IsEnabled));
        Tick(Cause(model, "heat"));
        Assert.Equal("heat", Stored("a").StressType);
        Tick(Cause(model, "heat"));
        Assert.Null(Stored("a").StressType);
        Tick(Cause(model, "pest"));
        Tick(Health(model, "healthy"));
        Assert.Null(Stored("a").StressType);
        Assert.All(model.CauseOptions, o => Assert.False(o.State));
    }

    [Fact]
    public void MarksTickAndUntick()
    {
        var model = Open();
        model.Filter = PhotoFilter.Everything;
        Tick(model.OldDamageOption);
        Tick(model.BadOption);
        Assert.Equal((true, "bad", "a"), (Stored("a").OldDamage, Stored("a").Usable, model.Current!.PhotoId));
        Tick(model.BadOption);
        Tick(model.OldDamageOption);
        Assert.Equal((false, null), (Stored("a").OldDamage, Stored("a").Usable));
    }

    [Fact]
    public void TheBoxesAreOffWhenThereIsNothingToLabel()
    {
        var model = new MainViewModel(Services, new AppSettings(Data.Root));
        model.Open();
        Assert.False(model.HasTargets);
        Assert.All(model.HealthOptions, o => Assert.False(o.IsEnabled));
    }

    [Fact]
    public void SelectedPhotosGetTheSameLabelAndLeaveTogether()
    {
        var model = Open();
        Press(model, AppKey.Grid);
        Assert.Equal(("No photos selected", false), (model.PanelTitle, model.HasTargets));
        model.ToggleSelect(model.Photos[0]);
        model.ToggleSelect(model.Photos[2]);
        Assert.Equal("Label 2 selected photos", model.PanelTitle);

        Tick(Health(model, "healthy"));
        Assert.Equal(("healthy", null, "healthy"), (Stored("a").Health, Stored("b").Health, Stored("c").Health));
        Assert.Equal(["b"], model.Photos.Select(p => p.PhotoId));
        Assert.Equal((1, 2, 0), (model.Left, model.Done, model.SelectedCount));
        Assert.Empty(Dialogs.Asked);
        Assert.Equal("2 photos moved to Labeled", model.Toast!.Text);

        Press(model, AppKey.Undo); // they come back, still selected
        Assert.Equal((null, null), (Stored("a").Health, Stored("c").Health));
        Assert.Equal(["a", "b", "c"], model.Photos.Select(p => p.PhotoId));
        Assert.Equal([true, false, true], model.Photos.Select(p => p.IsSelected));
    }

    [Fact]
    public void StressedPhotosInTheGridStayUntilDone()
    {
        var model = Open();
        Press(model, AppKey.Grid);
        model.ToggleSelect(model.Photos[0]);
        Tick(model.OldDamageOption);
        Tick(Health(model, "stressed"));
        Assert.Equal(3, model.Photos.Count);
        Assert.Contains("press Done", model.PanelHint);

        model.ClearSelectionCommand.Execute(null); // the Done button
        Assert.Equal(["b", "c"], model.Photos.Select(p => p.PhotoId));
        Assert.Equal(("stressed", true), (Stored("a").Health, Stored("a").OldDamage));
    }

    [Fact]
    public void ClickingAnotherPhotoMovesLabeledOnesOn()
    {
        var model = Open();
        Press(model, AppKey.Grid);
        model.ToggleSelect(model.Photos[0]);
        Tick(Health(model, "stressed"));
        model.ToggleSelect(model.Photos[1]);
        Assert.Equal(["b", "c"], model.Photos.Select(p => p.PhotoId));
        Assert.Equal([true, false], model.Photos.Select(p => p.IsSelected));
        Assert.Equal("Label 1 selected photo", model.PanelTitle);
    }

    [Fact]
    public void ABoxIsMixedWhenSelectedPhotosDiffer()
    {
        var model = Open();
        model.Filter = PhotoFilter.Everything;
        Tick(Health(model, "stressed"));
        Press(model, AppKey.Grid);
        model.SelectAllCommand.Execute(null);
        Assert.Null(Health(model, "stressed").State);
        Assert.False(Health(model, "healthy").State);
    }

    [Fact]
    public void ChangingLabelsThatDifferIsAskedFirst()
    {
        var model = Open();
        model.Filter = PhotoFilter.Everything;
        Tick(Health(model, "stressed"));
        Press(model, AppKey.Grid);
        model.SelectAllCommand.Execute(null);

        Dialogs.Answer = false;
        Tick(Health(model, "healthy"));
        Assert.Contains("1 of the 3 selected photos", Assert.Single(Dialogs.Asked));
        Assert.Equal(("stressed", null), (Stored("a").Health, Stored("b").Health));

        Dialogs.Answer = true;
        Tick(Health(model, "healthy"));
        Assert.Equal(("healthy", "healthy", "healthy"), (Stored("a").Health, Stored("b").Health, Stored("c").Health));
    }

    [Fact]
    public void ACauseGoesToTheStressedPhotosOfASelection()
    {
        var model = Open();
        model.Filter = PhotoFilter.Everything;
        Tick(Health(model, "stressed"));
        Press(model, AppKey.Grid);
        model.SelectAllCommand.Execute(null);
        Tick(Cause(model, "light"));
        Assert.Equal(("light", null), (Stored("a").StressType, Stored("b").StressType));
        Assert.True(Cause(model, "light").State);
    }

    [Fact]
    public void ShiftClickSelectsARangeAndEscapeClearsIt()
    {
        var model = Open("a", "b", "c", "d");
        Press(model, AppKey.Grid);
        model.ToggleSelect(model.Photos[1]);
        model.SelectRange(model.Photos[3]);
        Assert.Equal([false, true, true, true], model.Photos.Select(p => p.IsSelected));
        Press(model, AppKey.Escape);
        Assert.Equal(0, model.SelectedCount);
    }

    [Fact]
    public void KeysInTheGridActOnTheSelectionNotOnAHiddenPhoto()
    {
        var model = Open();
        Press(model, AppKey.Grid);
        Press(model, AppKey.Healthy, AppKey.Bad, AppKey.Next, AppKey.LabelDay);
        Assert.Equal((null, null), (Stored("a").Health, Stored("a").Usable));
        Assert.Equal(0, model.Index);

        model.ToggleSelect(model.Photos[1]);
        Press(model, AppKey.Stressed, AppKey.Type1);
        Assert.Equal(("stressed", "nutrient"), (Stored("b").Health, Stored("b").StressType));
        Assert.Null(Stored("a").Health);
    }

    [Fact]
    public void ATypedNoteIsSavedWhenMovingOn()
    {
        var model = Open();
        model.NoteText = "droopy";
        model.NextCommand.Execute(null);
        Assert.Equal("droopy", Stored("a").Note);
        Assert.Equal("", model.NoteText);
        model.PreviousCommand.Execute(null);
        Assert.Equal("droopy", model.NoteText);
        model.NoteText = "";
        model.SaveNote();
        Assert.Null(Stored("a").Note);
    }

    [Fact]
    public void ANoteCanBeGivenToTheSelection()
    {
        var model = Open();
        model.NoteText = "first";
        Press(model, AppKey.Grid);
        model.SelectAllCommand.Execute(null);
        Assert.Equal("", model.NoteText);
        Assert.Contains("different notes", model.PanelHint);
        model.NoteText = "after topping";
        model.ClearSelectionCommand.Execute(null); // saved for the photos it was typed for
        Assert.Equal(["after topping", "after topping", "after topping"],
            new[] { "a", "b", "c" }.Select(id => Stored(id).Note ?? ""));
    }
}

public sealed class UndoListTests : ViewModelTestBase
{
    [Fact]
    public void UndoAfterTheListWasReadAgainGoesToThePhoto()
    {
        var model = Open();
        Press(model, AppKey.Healthy);
        model.Filter = PhotoFilter.LikelyDark; // "a" is not in this list
        model.Filter = PhotoFilter.NeedsLabel;
        Press(model, AppKey.Undo);
        Assert.Equal(("a", 3), (model.Current!.PhotoId, model.Left));
    }
}

public sealed class SyncPanelTests : ViewModelTestBase
{
    [Fact]
    public async Task ThePreviewChangesNothingThenTheSyncBringsThePhotos()
    {
        var model = Open();
        Pi.AddPair("big_new", Pictures.Jpeg(), ts: TempData.BaseTs + 9 * 3600);

        await model.Sync.CheckAsync();
        Assert.True(model.Sync.CanSync);
        Assert.StartsWith("1 photo record waiting", model.Sync.Status);
        Assert.Equal(2, Pi.Names().Count);

        await model.Sync.RunAsync();
        Assert.StartsWith("Done. Copied 2", model.Sync.Status);
        Assert.False(model.Sync.IsProblem);
        Assert.False(model.Sync.CanSync);
        Assert.Empty(Pi.Names());
        Assert.Contains(model.Sync.Lines, l => l.Text.Contains("copied and verified: big_new.jpg"));
        Assert.Contains(model.Sync.Lines, l => l.Text.StartsWith("Added 1 photo(s)"));
        Assert.Contains(model.Sync.Lines, l => l.Text.StartsWith("Backup: "));
        Assert.Equal(4, model.Photos.Count); // the list was read again
    }

    [Fact]
    public async Task NothingWaiting()
    {
        var model = Open();
        await model.Sync.CheckAsync();
        Assert.False(model.Sync.CanSync);
        Assert.Equal("Nothing is waiting on the camera Pi.", model.Sync.Status);
    }

    [Fact]
    public async Task AConflictIsShownAndNothingIsDeleted()
    {
        var model = Open();
        Pi.AddPair("a", "different"u8.ToArray());
        await model.Sync.CheckAsync();
        Assert.True(model.Sync.IsProblem);
        Assert.Contains("different content", model.Sync.Status);
        Assert.False(model.Sync.CanSync);
        Assert.Equal(2, Pi.Names().Count);
    }

    [Fact]
    public async Task AProblemOnThePiIsListed()
    {
        var model = Open();
        Pi.Write("big_bad.json", "{nope");
        await model.Sync.CheckAsync();
        Assert.True(Assert.Single(model.Sync.Lines).IsProblem);
    }

    [Fact]
    public async Task AnUnreachablePiIsAMessageNotACrash()
    {
        var services = Services with { Remote = () => throw new IOException("ssh not found") };
        Core.Data.Dataset.Initialize(Data.Folder);
        var model = new MainViewModel(services, new AppSettings(Data.Root));
        model.Open();
        await model.Sync.CheckAsync();
        Assert.True(model.Sync.IsProblem);
        Assert.Contains("ssh not found", model.Sync.Status);
        Assert.False(model.Sync.IsBusy);
    }
}

public sealed class SettingsTests : IDisposable
{
    private readonly TempData _data = new(initialize: false);

    public void Dispose() => _data.Dispose();

    [Fact]
    public void OnlyAFolderThatExistsOffTheSystemDriveIsAccepted()
    {
        var model = new SettingsViewModel(new AppSettings(), systemDrive: null);
        model.DataRoot = Path.Combine(_data.Base, "nope");
        Assert.Null(model.Validate());
        Assert.Contains("does not exist", model.Error);
        model.DataRoot = _data.Root;
        Assert.Equal(_data.Root, model.Validate()!.DataRoot);
        Assert.Null(model.Error);

        var onSystem = new SettingsViewModel(new AppSettings(_data.Root), Path.GetPathRoot(_data.Root)!.TrimEnd('\\'));
        Assert.Null(onSystem.Validate());
        Assert.Contains("internal disk", onSystem.Error);
    }

    [Fact]
    public void SettingsAreSavedAndReadBack()
    {
        var file = Path.Combine(_data.Base, "profile", "settings.json");
        Assert.Equal(new AppSettings(), AppSettings.Load(file));
        new AppSettings(@"E:\data", @"E:\guide.md").Save(file);
        Assert.Equal(new AppSettings(@"E:\data", @"E:\guide.md"), AppSettings.Load(file));
        File.WriteAllText(file, "{broken");
        Assert.Equal(new AppSettings(), AppSettings.Load(file));
    }
}

public sealed class KeyMapTests
{
    [Theory]
    [InlineData(Key.H, AppKey.Healthy)]
    [InlineData(Key.S, AppKey.Stressed)]
    [InlineData(Key.U, AppKey.Unsure)]
    [InlineData(Key.B, AppKey.Bad)]
    [InlineData(Key.O, AppKey.OldDamage)]
    [InlineData(Key.N, AppKey.Note)]
    [InlineData(Key.Space, AppKey.Next)]
    [InlineData(Key.Right, AppKey.Next)]
    [InlineData(Key.Left, AppKey.Previous)]
    [InlineData(Key.Z, AppKey.Undo)]
    [InlineData(Key.D, AppKey.LabelDay)]
    [InlineData(Key.I, AppKey.Context)]
    [InlineData(Key.G, AppKey.Grid)]
    [InlineData(Key.OemQuestion, AppKey.Guide)]
    [InlineData(Key.Y, AppKey.Sync)]
    [InlineData(Key.D1, AppKey.Type1)]
    [InlineData(Key.NumPad5, AppKey.Type5)]
    [InlineData(Key.Escape, AppKey.Escape)]
    public void TheKeysOfTheBrowserTool(Key key, AppKey expected) =>
        Assert.Equal(expected, KeyMap.Map(key, ModifierKeys.None));

    [Fact]
    public void ShortcutsWithControlOrAltAreLeftAlone()
    {
        Assert.Null(KeyMap.Map(Key.H, ModifierKeys.Control));
        Assert.Null(KeyMap.Map(Key.D, ModifierKeys.Alt));
        Assert.Equal(AppKey.Guide, KeyMap.Map(Key.OemQuestion, ModifierKeys.Shift));
        Assert.Null(KeyMap.Map(Key.Q, ModifierKeys.None));
        Assert.False(KeyMap.Repeats(AppKey.Healthy));
    }
}

public sealed class ZoomTests
{
    private static ZoomState Photo(double pixelsPerUnit = 1)
    {
        var zoom = new ZoomState { PixelsPerUnit = pixelsPerUnit };
        zoom.SetView(1000, 600);
        zoom.SetImage(4000, 3000);
        return zoom;
    }

    [Fact]
    public void APhotoFirstFitsAndIsCentered()
    {
        var zoom = Photo();
        Assert.True(zoom.IsFit);
        Assert.Equal(0.2, zoom.Scale);
        Assert.Equal((100.0, 0.0), (zoom.OffsetX, zoom.OffsetY));
    }

    [Theory]
    [InlineData(1.0, 1.0)]
    [InlineData(1.5, 1 / 1.5)]
    public void DoubleClickTogglesBetweenFitAndOneHundredPercent(double pixelsPerUnit, double scale)
    {
        var zoom = Photo(pixelsPerUnit);
        zoom.Toggle(500, 300);
        Assert.Equal(scale, zoom.Scale, 10);
        Assert.False(zoom.IsFit);
        zoom.Toggle(10, 10);
        Assert.True(zoom.IsFit);
    }

    [Fact]
    public void ZoomingKeepsThePointUnderTheMouse()
    {
        var zoom = Photo();
        var (x, y) = ((500 - zoom.OffsetX) / zoom.Scale, (300 - zoom.OffsetY) / zoom.Scale);
        zoom.ZoomBy(4, 500, 300);
        Assert.Equal(500, zoom.OffsetX + x * zoom.Scale, 6);
        Assert.Equal(300, zoom.OffsetY + y * zoom.Scale, 6);
    }

    [Fact]
    public void ZoomHasLimitsAndPanningLeavesNoGap()
    {
        var zoom = Photo();
        zoom.ZoomBy(0.001, 0, 0);
        Assert.Equal(zoom.FitScale, zoom.Scale);
        zoom.ZoomBy(1000, 0, 0);
        Assert.Equal(8, zoom.Scale);
        zoom.Pan(1e9, 1e9);
        Assert.Equal((0.0, 0.0), (zoom.OffsetX, zoom.OffsetY));
        zoom.Pan(-1e9, -1e9);
        Assert.Equal((1000 - 4000 * 8.0, 600 - 3000 * 8.0), (zoom.OffsetX, zoom.OffsetY));
    }

    [Fact]
    public void AnotherViewCanShowTheSamePartOfTheScene()
    {
        var first = Photo();
        first.ZoomBy(5, 200, 150);
        var second = new ZoomState();
        second.SetView(1000, 600);
        second.SetImage(2000, 1500); // the same scene at half the size
        second.Apply(first.Framing);
        var (a, b) = (first.Framing, second.Framing);
        Assert.Equal(a.Zoom, b.Zoom, 6);
        Assert.Equal(a.CenterX, b.CenterX, 6);
        Assert.Equal(a.CenterY, b.CenterY, 6);
    }
}

public sealed class ContextTextTests
{
    [Fact]
    public void DosesAndEventsComeBeforeTheSensorTable()
    {
        var text = ContextViewModel.Format(new ContextData("2026-12-02",
            [new SensorSample(1796299200, 6, 900, 68.5, null, 50)],
            [new Dose(1796299300, "micro", 4, "veg", null)],
            null));
        Assert.True(text.IndexOf("Doses", StringComparison.Ordinal) < text.IndexOf("Sensors", StringComparison.Ordinal));
        Assert.Contains("micro", text);
        Assert.Contains("4.0 mL", text);
        Assert.Contains("6.00", text);
        Assert.Contains("grow records not set up yet", text);
    }
}
