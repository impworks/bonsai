using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;

namespace Bonsai.Tests.Common;

/// <summary>
/// Minimal <see cref="IWebHostEnvironment"/> for service-level tests (environment name "Test").
/// </summary>
public sealed class TestWebHostEnvironment : IWebHostEnvironment
{
    /// <param name="contentRootPath">Content root (usually <see cref="TestPaths.BonsaiProjectDir"/>).</param>
    /// <param name="webRootPath">Web root (usually a temp directory).</param>
    public TestWebHostEnvironment(string contentRootPath, string webRootPath)
    {
        ContentRootPath = contentRootPath;
        WebRootPath = webRootPath;
        ContentRootFileProvider = new PhysicalFileProvider(contentRootPath);
        WebRootFileProvider = new PhysicalFileProvider(webRootPath);
    }

    /// <inheritdoc />
    public string WebRootPath { get; set; }

    /// <inheritdoc />
    public IFileProvider WebRootFileProvider { get; set; }

    /// <inheritdoc />
    public string ApplicationName { get; set; } = "Bonsai";

    /// <inheritdoc />
    public IFileProvider ContentRootFileProvider { get; set; }

    /// <inheritdoc />
    public string ContentRootPath { get; set; }

    /// <inheritdoc />
    public string EnvironmentName { get; set; } = "Test";
}
