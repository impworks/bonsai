using System.Globalization;
using Bonsai.Code.Services;
using Bonsai.Code.Utils.Date;
using Newtonsoft.Json;

namespace Bonsai.Tests.Common;

/// <summary>
/// Process-wide culture and serialization defaults for tests.
/// Called automatically by the module initializer linked into every test project
/// (src/Tests/Shared/TestModuleInitializer.cs), so tests normally do not call it.
/// </summary>
public static class TestCulture
{
    /// <summary>
    /// Locale used by all tests (matches the "Locale" setting of BonsaiAppFactory).
    /// </summary>
    public const string Locale = "en-US";

    private static int _initialized;

    /// <summary>
    /// Sets en-US as the default culture (current thread and all new threads),
    /// sets the Bonsai locale and configures JsonConvert.DefaultSettings with the
    /// FuzzyDate / FuzzyRange converters exactly like Startup.Mvc.cs does.
    /// Safe to call multiple times.
    /// </summary>
    public static void Init()
    {
        var culture = CultureInfo.GetCultureInfo(Locale);

        // the thread-level values are reset on every call, the rest only once
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;

        if (Interlocked.Exchange(ref _initialized, 1) == 1)
            return;

        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;

        LocaleProvider.SetLocale(Locale);

        JsonConvert.DefaultSettings = () =>
        {
            var settings = new JsonSerializerSettings();
            settings.Converters.Add(new FuzzyDate.FuzzyDateJsonConverter());
            settings.Converters.Add(new FuzzyRange.FuzzyRangeJsonConverter());
            return settings;
        };
    }
}
