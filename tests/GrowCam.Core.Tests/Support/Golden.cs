using System.Text.Json;
using System.Text.Json.Nodes;

namespace GrowCam.Tests;

/// <summary>The inputs and answers recorded from the earlier Python tools, in tests/golden.</summary>
public static class Golden
{
    public static string Root { get; } = Find();

    public static string Path(params string[] parts) => System.IO.Path.Combine([Root, .. parts]);

    public static string Text(string name) => File.ReadAllText(Path("expected", name));

    public static JsonNode Json(string name) => JsonNode.Parse(Text(name))!;

    public static void CopyTree(string from, string to)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = System.IO.Path.Combine(to, System.IO.Path.GetRelativePath(from, file));
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }

    /// <summary>A path as the golden files write it.</summary>
    public static string Portable(string text, string root) =>
        text.Contains(root, StringComparison.Ordinal)
            ? text.Replace(root, "{root}").Replace('\\', '/')
            : text;

    /// <summary>Fails unless the two hold the same JSON, comparing numbers by value.</summary>
    public static void Same(JsonNode? expected, object? actual, JsonSerializerOptions? options = null)
    {
        var node = JsonSerializer.SerializeToNode(actual, options);
        Assert.True(JsonNode.DeepEquals(expected, node),
            $"expected {expected?.ToJsonString()}\nbut got  {node?.ToJsonString()}");
    }

    private static string Find()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var golden = System.IO.Path.Combine(folder.FullName, "tests", "golden");
            if (Directory.Exists(golden))
            {
                return golden;
            }
        }
        throw new DirectoryNotFoundException("tests/golden was not found above the test binaries");
    }
}
