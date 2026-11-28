using System.Text.RegularExpressions;
using Bonsai.Code.Services.Search;
using Bonsai.Data;
using Bonsai.Data.Models;
using Bonsai.Tests.Common;
using Microsoft.Extensions.DependencyInjection;

namespace Bonsai.Tests.UI.Infrastructure;

/// <summary>
/// Base class of the UI tests.
/// <list type="bullet">
/// <item><see cref="NewPageAsync"/> opens a page in a fresh browser context, logged in as the given role.</item>
/// <item>Every context is traced; when the test fails, the trace is saved to
/// TestResults/traces/{test}.zip in the repository root (open it with "playwright.ps1 show-trace" or trace.playwright.dev).</item>
/// <item>Helpers arrange data in process (through the app's services), which is faster and more stable than clicking.</item>
/// </list>
/// </summary>
public abstract class UiTestBase(UiAssemblyFixture fixture) : IAsyncLifetime
{
    private readonly List<IBrowserContext> _contexts = new();
    private readonly List<string> _jsErrors = new();

    protected UiAssemblyFixture Fixture { get; } = fixture;

    /// <summary>The hosted app.</summary>
    protected BonsaiAppFactory App => Fixture.App;

    /// <summary>Uncaught JavaScript errors of all pages opened by this test.</summary>
    protected IReadOnlyList<string> JsErrors => _jsErrors;

    #region Browser

    /// <summary>
    /// Opens a page in a new browser context with the app's base URL, logged in as <paramref name="role"/>.
    /// </summary>
    protected async Task<IPage> NewPageAsync(Role role = Role.Admin)
    {
        return await NewPageAsync(Fixture.BaseUrl, Fixture.GetStorageState(role));
    }

    /// <summary>
    /// Opens a page in a new traced browser context for any base URL (e.g. a separately hosted app).
    /// </summary>
    protected async Task<IPage> NewPageAsync(string baseUrl, string storageState)
    {
        var context = await Fixture.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = baseUrl,
            StorageState = storageState,
            Locale = TestCulture.Locale,
            ViewportSize = new ViewportSize { Width = 1280, Height = 900 }
        });
        _contexts.Add(context);

        await context.Tracing.StartAsync(new TracingStartOptions
        {
            Title = TestContext.Current.Test?.TestDisplayName,
            Screenshots = true,
            Snapshots = true
        });

        var page = await context.NewPageAsync();
        page.PageError += (_, error) =>
        {
            lock (_jsErrors)
                _jsErrors.Add(error);
        };
        return page;
    }

    /// <summary>
    /// Checks that no page of this test has thrown an uncaught JavaScript error.
    /// </summary>
    protected void AssertNoJsErrors()
    {
        lock (_jsErrors)
            Assert.True(_jsErrors.Count == 0, "Uncaught JavaScript errors:\n" + string.Join("\n", _jsErrors));
    }

    /// <summary>
    /// Waits for a toastr notification (shown after admin operations) with the given text.
    /// </summary>
    protected static async Task ExpectToastAsync(IPage page, string text)
    {
        await Expect(page.Locator("#toast-container").GetByText(text)).ToBeVisibleAsync();
    }

    /// <summary>
    /// Matches the main page URL (the calendar adds a "#cal-..." hash to it).
    /// </summary>
    protected static readonly Regex MainPageUrl = new(@"^https?://[^/]+/(#.*)?$");

    /// <summary>
    /// Relative URL of a page's front view.
    /// </summary>
    protected static string PageUrl(string key, string tab = null)
    {
        var url = "/p/" + Uri.EscapeDataString(key);
        return tab == null ? url : url + "/" + tab;
    }

    #endregion

    #region Data arrangement

    /// <summary>
    /// Runs an action within a DI scope of the app and saves the changes of <see cref="TestData"/> afterwards.
    /// </summary>
    protected async Task<T> ArrangeAsync<T>(Func<IServiceProvider, TestData, Task<T>> action)
    {
        using var scope = App.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var data = new TestData(db, App.MediaPath);
        var result = await action(scope.ServiceProvider, data);
        await data.SaveAsync();
        return result;
    }

    /// <summary>
    /// Creates a person page with a unique title (name + random suffix) and adds it to the search index,
    /// so that page pickers and the search find it.
    /// </summary>
    protected async Task<Page> CreatePersonAsync(string name, bool? isMale = null, string description = null)
    {
        var page = await ArrangeAsync((_, data) => Task.FromResult(data.Person(name, isMale, description: description)));
        await App.Services.GetRequiredService<ISearchEngine>().AddPageAsync(page);
        return page;
    }

    /// <summary>
    /// Returns a short random token for unique titles and emails.
    /// </summary>
    protected static string UniqueToken() => Guid.NewGuid().ToString("N")[..8];

    #endregion

    #region Lifetime

    public virtual ValueTask InitializeAsync() => default;

    public virtual async ValueTask DisposeAsync()
    {
        // TestState is filled in by xUnit v3 once the test has finished, before the test class is disposed
        var failed = TestContext.Current.TestState?.Result == TestResult.Failed;
        var traceName = failed ? GetTraceBaseName() : null;

        for (var i = 0; i < _contexts.Count; i++)
        {
            var context = _contexts[i];
            try
            {
                if (failed)
                {
                    var suffix = _contexts.Count > 1 ? $"-{i + 1}" : "";
                    var path = Path.Combine(TracesDirectory, traceName + suffix + ".zip");
                    await context.Tracing.StopAsync(new TracingStopOptions { Path = path });
                    TestContext.Current.AddAttachment("trace" + suffix, path);
                }
                else
                {
                    await context.Tracing.StopAsync();
                }
            }
            catch (PlaywrightException)
            {
                // the context may already be closed (e.g. the browser crashed): there is nothing to save
            }

            await context.DisposeAsync();
        }

        _contexts.Clear();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// TestResults/traces in the repository root (the directory CI uploads as an artifact).
    /// </summary>
    private static string TracesDirectory => Path.Combine(Path.GetDirectoryName(TestPaths.SourceDir)!, "TestResults", "traces");

    private static string GetTraceBaseName()
    {
        var test = TestContext.Current.Test;
        var name = test?.TestDisplayName ?? "unknown-test";
        return Regex.Replace(name, @"[^A-Za-z0-9_.-]+", "_").Trim('_');
    }

    #endregion
}
