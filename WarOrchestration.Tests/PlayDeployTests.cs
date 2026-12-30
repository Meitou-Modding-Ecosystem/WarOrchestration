using System.Diagnostics;

namespace War.Orchestration.Tests;

/// <summary>
/// The Play project's deploy (docs/play.md) into a scratch mods folder: a file in a mod's deployed <c>items/</c> that the repo no longer has is moved
/// to <c>stale-backup</c> beside the mods folder, keeping its path, and one the repo still has stays. The game finds art by bare file name across
/// every mod, so a leftover would replace the current file.
/// </summary>
public sealed class PlayDeployTests
{
    [Fact]
    public void A_build_with_nothing_deployed_yet_succeeds()
    {
        string root = Path.Combine(Path.GetTempPath(), "PlayDeployTests-" + Guid.NewGuid().ToString("N"));
        string mods = Path.Combine(root, "mods");
        Directory.CreateDirectory(mods);

        try
        {
            var (code, output) = MoveStaleAssets(mods);

            Assert.True(code == 0, output);
            Assert.False(Directory.Exists(Path.Combine(root, "stale-backup")), output);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void A_leftover_item_moves_to_the_backup_and_a_current_one_stays()
    {
        string root = Path.Combine(Path.GetTempPath(), "PlayDeployTests-" + Guid.NewGuid().ToString("N"));
        string mods = Path.Combine(root, "mods");
        string items = Path.Combine(mods, ModFolder(), "items");
        string leftover = Path.Combine(items, "animations", "gone.skeleton");
        Directory.CreateDirectory(Path.GetDirectoryName(leftover)!);
        File.WriteAllText(leftover, "old");

        try
        {
            var (code, output) = MoveStaleAssets(mods);

            Assert.True(code == 0, output);
            Assert.False(File.Exists(leftover), output);
            Assert.Equal("old", File.ReadAllText(Path.Combine(root, "stale-backup", ModFolder(), "items", "animations", "gone.skeleton")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void An_item_the_repo_still_has_stays_deployed()
    {
        string root = Path.Combine(Path.GetTempPath(), "PlayDeployTests-" + Guid.NewGuid().ToString("N"));
        string mods = Path.Combine(root, "mods");
        string source = Path.Combine(RepoRoot(), ModFolder(), "items", "PlayDeployTests-kept.txt");
        string deployed = Path.Combine(mods, ModFolder(), "items", "PlayDeployTests-kept.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        Directory.CreateDirectory(Path.GetDirectoryName(deployed)!);
        File.WriteAllText(source, "current");
        File.WriteAllText(deployed, "current");

        try
        {
            var (code, output) = MoveStaleAssets(mods);

            Assert.True(code == 0, output);
            Assert.True(File.Exists(deployed), output);
            Assert.False(Directory.Exists(Path.Combine(root, "stale-backup")), output);
        }
        finally
        {
            File.Delete(source);
            if (Directory.GetFileSystemEntries(Path.GetDirectoryName(source)!).Length == 0) Directory.Delete(Path.GetDirectoryName(source)!);
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Runs the Play project's <c>PlayDeployAssets</c> and <c>PlayMoveStaleAssets</c> targets against <paramref name="mods"/>; the exit code and the build's output.
    /// </summary>
    static (int Code, string Output) MoveStaleAssets(string mods)
    {
        string dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host ? host : "dotnet";
        var start = new ProcessStartInfo(dotnet)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = RepoRoot(),
        };
        foreach (string arg in new[] { "msbuild", Path.Combine("Play", "Play.csproj"), "-t:PlayDeployAssets;PlayMoveStaleAssets", "-nologo", "-p:PlayDeploy=true",
                     $"-p:KenshiModsDir={mods}{Path.DirectorySeparatorChar}" })
            start.ArgumentList.Add(arg);

        using var process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output);
    }

    /// <summary>
    /// The folder of the repo's first mod (one with a meitou.json beside its project), which is also its folder in the mods folder.
    /// </summary>
    static string ModFolder() =>
        Directory.GetDirectories(RepoRoot())
            .Select(Path.GetFileName)
            .OfType<string>()
            .Order(StringComparer.Ordinal)
            .First(name => File.Exists(Path.Combine(RepoRoot(), name, "meitou.json")) && File.Exists(Path.Combine(RepoRoot(), name, name + ".csproj")));

    /// <summary>
    /// The repo's root (the folder holding Play/Play.csproj), found walking up from the test's output folder.
    /// </summary>
    static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Play", "Play.csproj"))) return dir.FullName;

        throw new DirectoryNotFoundException("No Play/Play.csproj above " + AppContext.BaseDirectory);
    }
}
