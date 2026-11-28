namespace Bonsai.Tests.Common;

/// <summary>
/// Well-known paths of the source tree, resolved relative to the test binaries.
/// </summary>
public static class TestPaths
{
    private static readonly Lazy<string> _bonsaiProjectDir = new(FindBonsaiProjectDir);

    /// <summary>
    /// Absolute path of the "src/Bonsai" project directory (the one containing Bonsai.csproj).
    /// Used as the content root of the app under test.
    /// </summary>
    public static string BonsaiProjectDir => _bonsaiProjectDir.Value;

    /// <summary>
    /// Absolute path of the "src" directory.
    /// </summary>
    public static string SourceDir => Path.GetDirectoryName(BonsaiProjectDir)!;

    /// <summary>
    /// Folder with the demo seed files (descriptions, facts, sample media): src/Bonsai/Data/Utils/Seed.
    /// </summary>
    public static string SeedPath => Path.Combine(BonsaiProjectDir, "Data", "Utils", "Seed");

    /// <summary>
    /// Folder with the sample media files used by the seed: src/Bonsai/Data/Utils/Seed/Media.
    /// </summary>
    public static string SeedMediaSourcePath => Path.Combine(SeedPath, "Media");

    /// <summary>
    /// The real web root of the app: src/Bonsai/wwwroot.
    /// Treat it as read-only: tests must never write into it (use a temp copy instead).
    /// </summary>
    public static string WwwRootPath => Path.Combine(BonsaiProjectDir, "wwwroot");

    /// <summary>
    /// Walks up from the test binaries until "src/Bonsai/Bonsai.csproj" is found.
    /// </summary>
    private static string FindBonsaiProjectDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "Bonsai", "Bonsai.csproj");
            if (File.Exists(candidate))
                return Path.GetDirectoryName(candidate)!;

            // the walk may also start inside "src" itself
            candidate = Path.Combine(dir.FullName, "Bonsai", "Bonsai.csproj");
            if (File.Exists(candidate))
                return Path.GetDirectoryName(candidate)!;

            dir = dir.Parent;
        }

        throw new InvalidOperationException($"Could not locate src/Bonsai/Bonsai.csproj above '{AppContext.BaseDirectory}'.");
    }
}
