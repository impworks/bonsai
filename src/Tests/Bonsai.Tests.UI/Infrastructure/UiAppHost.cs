using Bonsai.Tests.Common;

namespace Bonsai.Tests.UI.Infrastructure;

/// <summary>
/// Creates app hosts for the UI tests.
/// </summary>
public static class UiAppHost
{
    /// <summary>
    /// Creates a Kestrel-hosted app (not started yet: call WaitForStartupAsync).
    /// </summary>
    public static BonsaiAppFactory Create(bool createDefaultAdmin = true, bool createDefaultPages = true)
    {
        return new BonsaiAppFactory(new BonsaiAppOptions
        {
            UseKestrel = true,
            CreateDefaultAdmin = createDefaultAdmin,
            CreateDefaultPages = createDefaultPages
        });
    }
}
