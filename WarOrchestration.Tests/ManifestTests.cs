using System.Text.Json;
using Meitou.Modding;

namespace War.Orchestration.Tests;

/// <summary>
/// The manifest and the code agree: the loader refuses a mod whose entry is missing or whose id differs from what its code registers under, and
/// War Orchestration loads only after Logistics Core.
/// </summary>
public sealed class ManifestTests
{
    [Fact]
    public void The_manifest_names_the_entry_its_id_and_logistics_core()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(ManifestPath()));
        var root = manifest.RootElement;

        var entry = typeof(WarOrchestrationEntry).Assembly.GetType(root.GetProperty("entry").GetString()!);
        var dependency = root.GetProperty("dependencies").EnumerateArray().Single();

        Assert.NotNull(entry);
        Assert.True(typeof(IMod).IsAssignableFrom(entry));
        Assert.Equal(WarOrchestrationEntry.Id, root.GetProperty("id").GetString());
        Assert.Equal(WarOrchestrationEntry.LogisticsCoreId, dependency.GetProperty("id").GetString());
    }

    /// <summary>
    /// The mod's own manifest in the repo (the output folder may hold Logistics Core's too, built from a local clone).
    /// </summary>
    static string ManifestPath()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string path = Path.Combine(dir.FullName, "WarOrchestration", "meitou.json");
            if (File.Exists(path)) return path;
        }

        throw new FileNotFoundException("No WarOrchestration/meitou.json above " + AppContext.BaseDirectory);
    }
}
