using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Bonsai.Code.Utils.Helpers;

/// <summary>
/// Helper methods for running external processes.
/// </summary>
public static class ProcessHelper
{
    /// <summary>
    /// Invokes the process and returns its exit code.
    /// </summary>
    public static async Task<int> InvokeAsync(string file, string args, CancellationToken token = default)
    {
        var result = await RunAsync(file, args, token);
        return result.ExitCode;
    }

    /// <summary>
    /// Invokes the process and throws an exception if it exits with a non-zero code.
    /// </summary>
    public static async Task InvokeCheckedAsync(string file, string args, CancellationToken token = default)
    {
        var result = await RunAsync(file, args, token);
        if (result.ExitCode != 0)
            throw new InvalidOperationException($"Process '{Path.GetFileName(file)}' exited with code {result.ExitCode}: {GetTail(result.Error)}");
    }

    /// <summary>
    /// Invokes the process and returns its output as a string.
    /// </summary>
    public static async Task<string> GetOutputAsync(string file, string args, CancellationToken token = default)
    {
        var result = await RunAsync(file, args, token);
        return result.Output;
    }

    #region Private helpers

    /// <summary>
    /// Creates a configures Process.
    /// </summary>
    private static Process CreateProcess(string file, string args)
    {
        return new Process
        {
            EnableRaisingEvents = true,
            StartInfo =
            {
                FileName = file,
                Arguments = args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };
    }

    /// <summary>
    /// Runs the process to completion, draining both output streams to avoid blocking on a full pipe.
    /// </summary>
    private static async Task<(int ExitCode, string Output, string Error)> RunAsync(string file, string args, CancellationToken token)
    {
        using var proc = CreateProcess(file, args);
        proc.Start();
        var stdout = proc.StandardOutput.ReadToEndAsync();
        var stderr = proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync(token);
        var output = await stdout;
        var error = await stderr;
        return (proc.ExitCode, output, error);
    }

    /// <summary>
    /// Returns the last part of the process' error output for diagnostics.
    /// </summary>
    private static string GetTail(string text, int length = 2000)
    {
        text = text?.Trim() ?? "";
        return text.Length > length ? "..." + text[^length..] : text;
    }

    #endregion
}
