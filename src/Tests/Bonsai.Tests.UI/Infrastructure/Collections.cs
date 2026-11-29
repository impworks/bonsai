namespace Bonsai.Tests.UI.Infrastructure;

/// <summary>
/// Collection names of the UI tests.
/// Test classes without a collection run in parallel against the shared app host and only touch their own data.
/// </summary>
public static class Collections
{
    /// <summary>
    /// Tests that change global state of the shared host (dynamic config, e.g. AllowGuests).
    /// They run alone, after all parallel tests, and restore what they change.
    /// </summary>
    public const string Exclusive = "Exclusive";

    /// <summary>
    /// Tests that start their own app host (e.g. first-run registration). They run alone, because some
    /// state of the app is process-wide (the dynamic config cache of BonsaiConfigService).
    /// </summary>
    public const string SeparateHost = "SeparateHost";
}

[CollectionDefinition(Collections.Exclusive, DisableParallelization = true)]
public sealed class ExclusiveCollection;

[CollectionDefinition(Collections.SeparateHost, DisableParallelization = true)]
public sealed class SeparateHostCollection;
