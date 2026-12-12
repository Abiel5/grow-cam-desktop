namespace GrowCam.App.ViewModels;

public enum GuideKind
{
    Title,
    Heading,
    Bullet,
    Text,
}

public sealed record GuideBlock(GuideKind Kind, string Text);

/// <summary>Just enough Markdown for the labeling guide: headings, bullets and paragraphs.</summary>
public static class Guide
{
    public static IReadOnlyList<GuideBlock> Parse(string markdown)
    {
        var blocks = new List<GuideBlock>();
        var open = false; // whether the next plain line continues the last block
        foreach (var raw in markdown.Replace("`", "").ReplaceLineEndings("\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                open = false;
            }
            else if (line.StartsWith('#'))
            {
                var level = line.Length - line.TrimStart('#').Length;
                blocks.Add(new GuideBlock(level == 1 ? GuideKind.Title : GuideKind.Heading, line.TrimStart('#').Trim()));
                open = false;
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                blocks.Add(new GuideBlock(GuideKind.Bullet, line[2..].Trim()));
                open = true;
            }
            else if (open)
            {
                blocks[^1] = blocks[^1] with { Text = blocks[^1].Text + " " + line };
            }
            else
            {
                blocks.Add(new GuideBlock(GuideKind.Text, line));
                open = true;
            }
        }
        return blocks;
    }
}
