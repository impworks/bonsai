namespace Bonsai.Tests.Common;

/// <summary>
/// A uniquely named directory under "%TEMP%/bonsai-tests" that is deleted (best effort) on dispose.
/// </summary>
public sealed class TempDirectory : IDisposable
{
    /// <summary>
    /// Root folder for all temporary test directories.
    /// </summary>
    public static string Root => System.IO.Path.Combine(System.IO.Path.GetTempPath(), "bonsai-tests");

    /// <summary>
    /// Creates a new empty directory.
    /// </summary>
    /// <param name="prefix">Optional readable prefix of the folder name (e.g. "app", "media").</param>
    public TempDirectory(string prefix = null)
    {
        var name = (string.IsNullOrEmpty(prefix) ? "" : prefix + "-") + Guid.NewGuid().ToString("N")[..12];
        Path = System.IO.Path.Combine(Root, name);
        Directory.CreateDirectory(Path);
    }

    /// <summary>
    /// Absolute path of the directory.
    /// </summary>
    public string Path { get; }

    /// <summary>
    /// Combines the directory path with the given relative parts.
    /// </summary>
    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, ..parts]);

    /// <summary>
    /// Recursively copies the contents of <paramref name="source"/> into <paramref name="target"/>.
    /// </summary>
    /// <param name="source">Existing source directory.</param>
    /// <param name="target">Target directory (created if missing).</param>
    /// <param name="exclude">Optional predicate for full source paths (files or directories) to skip.</param>
    public static void CopyRecursive(string source, string target, Func<string, bool> exclude = null)
    {
        Directory.CreateDirectory(target);

        foreach (var file in Directory.EnumerateFiles(source))
        {
            if (exclude?.Invoke(file) == true)
                continue;

            File.Copy(file, System.IO.Path.Combine(target, System.IO.Path.GetFileName(file)), true);
        }

        foreach (var dir in Directory.EnumerateDirectories(source))
        {
            if (exclude?.Invoke(dir) == true)
                continue;

            CopyRecursive(dir, System.IO.Path.Combine(target, System.IO.Path.GetFileName(dir)), exclude);
        }
    }

    /// <summary>
    /// Deletes the directory. Failures (e.g. files still locked by a process) are ignored.
    /// </summary>
    public void Dispose()
    {
        TryDelete(Path);
    }

    /// <summary>
    /// Deletes a directory recursively, ignoring all errors.
    /// </summary>
    public static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, true);
        }
        catch
        {
            // best effort: locked files are left for the OS temp cleanup
        }
    }

    /// <inheritdoc />
    public override string ToString() => Path;
}
