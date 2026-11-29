namespace Bonsai.Tests.Integration.Infrastructure;

/// <summary>
/// Tests that depend on the process-wide dynamic config cache of BonsaiConfigService
/// (the hosted app and the TreeLayoutJob test, which needs a non-default TreeKinds setting).
/// They run one after another and never in parallel with other tests.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class GlobalStateCollection
{
    public const string Name = "Global state (dynamic config cache)";
}
