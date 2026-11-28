using System.IO;
using System.Runtime.InteropServices;

namespace Bonsai.Code.Utils.Helpers;

/// <summary>
/// Locates native executables used by the application (graphviz, ffmpeg).
/// </summary>
public static class ExternalToolHelper
{
    /// <summary>
    /// Returns the path to an external executable.
    /// A copy shipped next to the app ("External/{folder}/{name}") wins;
    /// otherwise the bare name is returned so that it is looked up on PATH,
    /// which is where OS packages (apt, apk, winget) put it.
    /// </summary>
    /// <param name="contentRoot">Application content root.</param>
    /// <param name="folder">Subfolder of "External" (e.g. "ffmpeg").</param>
    /// <param name="name">Executable name without extension (e.g. "ffprobe").</param>
    public static string GetPath(string contentRoot, string folder, string name)
    {
        var executable = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? name + ".exe" : name;
        var local = Path.Combine(contentRoot, "External", folder, executable);
        return File.Exists(local) ? local : executable;
    }
}
