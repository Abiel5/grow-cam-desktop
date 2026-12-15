using GrowCam.App.ViewModels;
using GrowCam.Core.Data;

namespace GrowCam.Tests;

public sealed class BoxScreenTests : ViewModelTestBase
{
    private static readonly BoxArea Area = new(1, 2, 3, 4);

    [Fact]
    public void AStressBoxKeepsThePhotoUpForMoreBoxesAndACause()
    {
        var model = Open();
        model.DrawBox(Area, oldDamage: false);
        model.DrawBox(Area with { X = 9 }, oldDamage: false);
        Assert.Equal(("a", "stressed", 2),
            (model.Current!.PhotoId, model.Current.View.Health, model.Current.View.Boxes.Count));

        Press(model, AppKey.Type4);
        Assert.Equal(("b", "pest"), (model.Current.PhotoId, Stored("a").StressType));
        Assert.Equal(2, Stored("a").Boxes.Count);
    }

    [Fact]
    public void ABoxCanBeRemovedAndUndone()
    {
        var model = Open();
        model.DrawBox(Area, oldDamage: true);
        Assert.Null(model.Current!.View.Health);

        model.RemoveBox(model.Current.View.Boxes[0]);
        Assert.Empty(model.Current.View.Boxes);
        Press(model, AppKey.Undo);
        Assert.Equal(BoxKind.OldDamage, Assert.Single(model.Current.View.Boxes).Kind);
    }
}
