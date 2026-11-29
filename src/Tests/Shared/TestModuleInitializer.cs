using System.Reflection;
using System.Runtime.CompilerServices;
using Bonsai.Tests.Common;

namespace Bonsai.Tests;

/// <summary>
/// Linked into every test project by src/Tests/Directory.Build.props.
/// Runs once when the test assembly is loaded, before any test or fixture.
/// </summary>
internal static class TestModuleInitializer
{
#pragma warning disable CA2255 // ModuleInitializer is intended here: test assemblies need global culture setup
    [ModuleInitializer]
    internal static void Initialize()
    {
        TestCulture.Init();

        // Same switches the app sets in Startup.ConfigureServices; needed by tests that use Npgsql directly.
        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
        AppContext.SetSwitch("Npgsql.DisableDateTimeInfinityConversions", true);

        InitRuntimeHelper();
    }

    /// <summary>
    /// Bonsai's RuntimeHelper discovers IMapped (Mapster) configurations in the assemblies whose
    /// name starts with the entry assembly name. In a test run the entry assembly is the test project,
    /// so no mappings would be found. Initialize RuntimeHelper once with Bonsai as the entry assembly,
    /// then restore the real one (xunit v3 discovers tests through the entry assembly).
    /// </summary>
    private static void InitRuntimeHelper()
    {
        var entry = Assembly.GetEntryAssembly();
        Assembly.SetEntryAssembly(typeof(Bonsai.Program).Assembly);
        try
        {
            _ = Bonsai.Code.Infrastructure.RuntimeHelper.OwnAssemblies;
        }
        finally
        {
            Assembly.SetEntryAssembly(entry);
        }
    }
#pragma warning restore CA2255
}
