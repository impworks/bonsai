using Bonsai.Code.Services.Config;

namespace Bonsai.Tests.Common;

/// <summary>
/// Helpers for the few process-wide statics of the app.
/// </summary>
public static class GlobalState
{
    /// <summary>
    /// Clears the static dynamic config cache of <see cref="BonsaiConfigService"/>, so the next
    /// GetDynamicConfig() call reloads it from the database of whoever calls it.
    /// Call it after a test changes the DynamicConfig table directly (the cache is shared by
    /// all TestServices instances and app hosts in the process). Tests that change the dynamic
    /// config should run in a non-parallel collection.
    /// </summary>
    public static void ResetDynamicConfigCache()
    {
        // ResetCache() works on a static field; the instance members are not used
        new BonsaiConfigService(null, new StaticConfig()).ResetCache();
    }
}
