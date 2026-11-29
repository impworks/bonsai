using System.Diagnostics;
using System.Runtime.InteropServices;
using Bonsai.Code.Utils.Helpers;
using Xunit;

namespace Bonsai.Tests.Common;

/// <summary>
/// Guards for tests that need native tools or Docker.
///
/// A missing dependency fails the test when the "CI" environment variable is set
/// (GitHub Actions sets CI=true), so a misconfigured runner never passes silently.
/// Locally the test is skipped with a hint to run src/Tests/scripts/setup-tools.(ps1|sh).
/// </summary>
/// <example>
/// <code>
/// [Fact]
/// public async Task Renders_tree()
/// {
///     var dot = ExternalTools.Require(ExternalTools.Dot);
///     ...
/// }
/// </code>
/// </example>
public static class ExternalTools
{
    /// <summary>Graphviz "dot" (resolved from External/graphviz or PATH).</summary>
    public const string Dot = "dot";

    /// <summary>"ffmpeg" (resolved from External/ffmpeg or PATH).</summary>
    public const string Ffmpeg = "ffmpeg";

    /// <summary>"ffprobe" (resolved from External/ffmpeg or PATH).</summary>
    public const string Ffprobe = "ffprobe";

    private static readonly Lazy<string> _dockerError = new(CheckDocker);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<string>> _probeErrors = new();

    /// <summary>
    /// True when running in CI (the "CI" environment variable is set to anything but "false" / "0").
    /// </summary>
    public static bool IsCI
    {
        get
        {
            var value = Environment.GetEnvironmentVariable("CI");
            return !string.IsNullOrEmpty(value) && value != "false" && value != "0";
        }
    }

    /// <summary>
    /// Returns the full path of the tool, resolved like the app does (src/Bonsai/External/{folder} first, then PATH),
    /// or null when it cannot be found.
    /// </summary>
    /// <param name="tool"><see cref="Dot"/>, <see cref="Ffmpeg"/> or <see cref="Ffprobe"/>.</param>
    public static string Find(string tool)
    {
        var path = ExternalToolHelper.GetPath(TestPaths.BonsaiProjectDir, GetFolder(tool), tool);
        if (Path.IsPathRooted(path))
            return path;

        return FindOnPath(path);
    }

    /// <summary>
    /// Returns the full path of the tool, or fails (CI) / skips (local) the current test when it is missing
    /// or does not work. The tool is probed once per process: "dot" must render a trivial graph as JSON
    /// (a copied Graphviz folder without registered plugins fails here: run "dot -c" in it),
    /// ffmpeg / ffprobe must answer "-version".
    /// </summary>
    /// <param name="tool"><see cref="Dot"/>, <see cref="Ffmpeg"/> or <see cref="Ffprobe"/>.</param>
    public static string Require(string tool)
    {
        var path = Find(tool);
        if (path == null)
        {
            Missing($"'{tool}' was found neither in src/Bonsai/External/{GetFolder(tool)} nor on PATH.");
            return null; // unreachable: Missing always throws
        }

        var error = _probeErrors.GetOrAdd(path, p => new Lazy<string>(() => Probe(tool, p))).Value;
        if (error != null)
            Missing($"'{path}' does not work: {error}");

        return path;
    }

    /// <summary>
    /// Ensures a Docker daemon is reachable (for Testcontainers), or fails (CI) / skips (local) the current test.
    /// The check runs "docker version" once per process.
    /// </summary>
    public static void RequireDocker()
    {
        if (_dockerError.Value is { } error)
            Missing("Docker is not available: " + error);
    }

    private static void Missing(string message)
    {
        if (IsCI)
            Assert.Fail(message + " The CI environment must provide all test dependencies.");

        var script = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? "pwsh src/Tests/scripts/setup-tools.ps1"
            : "src/Tests/scripts/setup-tools.sh";

        Assert.Skip($"{message} Run '{script}' (or start Docker) to enable this test.");
    }

    private static string GetFolder(string tool)
    {
        return tool switch
        {
            Dot => "graphviz",
            Ffmpeg or Ffprobe => "ffmpeg",
            _ => throw new ArgumentException($"Unknown tool '{tool}'.", nameof(tool))
        };
    }

    private static string FindOnPath(string executable)
    {
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        foreach (var dir in dirs)
        {
            try
            {
                var candidate = Path.Combine(dir.Trim('"'), executable);
                if (File.Exists(candidate))
                    return candidate;
            }
            catch (ArgumentException)
            {
                // malformed PATH entry
            }
        }

        return null;
    }

    /// <summary>
    /// Returns null if the tool works, or an error description otherwise.
    /// </summary>
    private static string Probe(string tool, string path)
    {
        return tool == Dot
            ? Run(path, "-Tjson", "digraph { a -> b }")
            : Run(path, "-version");
    }

    /// <summary>
    /// Returns null if a Docker daemon responds, or an error description otherwise.
    /// </summary>
    private static string CheckDocker()
    {
        return Run("docker", "version --format {{.Server.Version}}");
    }

    /// <summary>
    /// Runs a process and returns null on success (exit code 0 and some output), or an error description.
    /// </summary>
    private static string Run(string fileName, string args, string stdin = null)
    {
        try
        {
            var psi = new ProcessStartInfo(fileName, args)
            {
                RedirectStandardInput = stdin != null,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc == null)
                return $"failed to start '{fileName}'.";

            var stdout = proc.StandardOutput.ReadToEndAsync();
            var stderr = proc.StandardError.ReadToEndAsync();

            if (stdin != null)
            {
                proc.StandardInput.Write(stdin);
                proc.StandardInput.Close();
            }

            if (!proc.WaitForExit(TimeSpan.FromSeconds(30)))
            {
                try { proc.Kill(true); } catch { /* ignore */ }
                return $"'{fileName} {args}' timed out.";
            }

            return proc.ExitCode == 0 && !string.IsNullOrWhiteSpace(stdout.Result)
                ? null
                : $"'{fileName} {args}' exited with code {proc.ExitCode}: {stderr.Result.Trim()}";
        }
        catch (Exception ex)
        {
            return $"'{fileName}' could not be started ({ex.Message}).";
        }
    }
}
