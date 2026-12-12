using GrowCam.Core.Imaging;

namespace GrowCam.Tests;

public sealed class SharpnessTests
{
    [Fact]
    public void SharperScoresHigherAndBlurLowersTheScore()
    {
        var sharp = Pictures.Blocks(400, 300);
        var soft = Sharpness.Score(Pictures.Blur(sharp, 2));
        var softer = Sharpness.Score(Pictures.Blur(sharp, 6));
        Assert.True(Sharpness.Score(sharp) > soft);
        Assert.True(soft > softer);
    }

    [Fact]
    public void AFlatImageScoresNearZero() =>
        Assert.True(Sharpness.Score(Pictures.Flat(200, 200, 90, 90, 90)) < 1.0);

    [Fact]
    public void TheCropChoosesWhatIsMeasured()
    {
        var image = Pictures.Flat(400, 300, 100, 100, 100);
        Pictures.Paste(image, Pictures.Blocks(200, 300)); // detail only in the left half
        var left = Sharpness.Score(image, new Crop(0, 0, 0.5, 1));
        var right = Sharpness.Score(image, new Crop(0.5, 0, 1, 1));
        Assert.True(left > right * 10);
    }

    [Fact]
    public void CropParsing()
    {
        Assert.Equal(new Crop(0.1, 0.2, 0.9, 0.8), Crop.Parse("0.1,0.2,0.9,0.8"));
        foreach (var bad in new[] { "0,0,1", "0.5,0,0.2,1", "0,0,1.5,1", "a,b,c,d", "nan,0,1,1" })
        {
            Assert.Throws<FormatException>(() => Crop.Parse(bad));
        }
    }
}

public sealed class ColorStatsTests
{
    [Fact]
    public void GrayHasEqualSharesAndKnownLuma()
    {
        var measure = ColorStats.Measure(Pictures.Flat(40, 40, 100, 100, 100));
        Assert.Equal(100, measure.Luma, 3);
        Assert.Equal(1.0 / 3, measure.Red, 4);
        Assert.Equal(1.0 / 3, measure.Blue, 4);
    }

    [Fact]
    public void AWarmImageHasMoreRedThanBlue()
    {
        var measure = ColorStats.Measure(Pictures.Flat(40, 40, 180, 100, 40));
        Assert.True(measure.Red > measure.Blue);
        Assert.Equal(180.0 / 320, measure.Red, 4);
    }

    [Fact]
    public void ABlackImageDoesNotDivideByZero() =>
        Assert.Equal(0, ColorStats.Measure(Pictures.Flat(10, 10, 0, 0, 0)).Luma);

    [Fact]
    public void ACropMeasuresOnlyThatPart()
    {
        var image = Pictures.Flat(40, 40, 50, 50, 50);
        Pictures.Paint(image, 20, 0, 20, 40, 200, 200, 200);
        Assert.Equal(200, ColorStats.Measure(image, new Crop(0.5, 0, 1, 1)).Luma, 3);
        Assert.Equal(50, ColorStats.Measure(image, new Crop(0, 0, 0.5, 1)).Luma, 3);
    }

    [Fact]
    public void SummaryMeanAndSpread()
    {
        var summary = ColorStats.Summarize([new(100, 0.30, 0.30), new(110, 0.34, 0.30)]);
        Assert.Equal((105, 10), (summary.Mean.Luma, summary.Spread.Luma));
        Assert.Equal(0.04, summary.Spread.Red, 10);
        Assert.Equal(0, summary.Spread.Blue);
    }
}
