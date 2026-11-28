using Bonsai.Areas.Admin.Logic.MediaHandlers;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Bmp;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Tiff;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;

namespace Bonsai.Tests.Unit.Admin;

/// <summary>
/// Image decoding is restricted to JPEG and PNG, so that the parsers of other formats
/// (e.g. TIFF) are never reachable from uploaded files or client-generated previews.
/// </summary>
public class MediaHandlerHelperTests
{
    public static TheoryData<string> AllowedFormats => new() { "jpeg", "png" };
    public static TheoryData<string> RejectedFormats => new() { "tiff", "bmp", "gif", "webp" };

    [Theory]
    [MemberData(nameof(AllowedFormats))]
    public async Task Loads_allowed_formats(string format)
    {
        var ct = TestContext.Current.CancellationToken;
        using var stream = await EncodeAsync(format, ct);

        using var image = await MediaHandlerHelper.LoadImageAsync(stream, ct);

        Assert.Equal(8, image.Width);
        Assert.Equal(6, image.Height);
    }

    [Theory]
    [MemberData(nameof(RejectedFormats))]
    public async Task Rejects_other_formats(string format)
    {
        var ct = TestContext.Current.CancellationToken;
        using var stream = await EncodeAsync(format, ct);

        await Assert.ThrowsAsync<UnknownImageFormatException>(() => MediaHandlerHelper.LoadImageAsync(stream, ct));
    }

    [Fact]
    public async Task Rejects_other_formats_from_files_regardless_of_extension()
    {
        var ct = TestContext.Current.CancellationToken;
        var path = Path.Combine(Path.GetTempPath(), $"bonsai-{Guid.NewGuid():N}.jpg");
        try
        {
            await using (var stream = await EncodeAsync("tiff", ct))
            await using (var file = File.Create(path))
                await stream.CopyToAsync(file, ct);

            await Assert.ThrowsAsync<UnknownImageFormatException>(() => MediaHandlerHelper.LoadImageAsync(path, ct));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Creates a small image in the specified format (encoders are unaffected by the restriction).
    /// </summary>
    private static async Task<MemoryStream> EncodeAsync(string format, CancellationToken ct)
    {
        IImageEncoder encoder = format switch
        {
            "jpeg" => new JpegEncoder(),
            "png" => new PngEncoder(),
            "tiff" => new TiffEncoder(),
            "bmp" => new BmpEncoder(),
            "gif" => new GifEncoder(),
            "webp" => new WebpEncoder(),
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };

        using var image = new Image<Rgb24>(8, 6, new Rgb24(10, 20, 30));
        var stream = new MemoryStream();
        await image.SaveAsync(stream, encoder, ct);
        stream.Position = 0;
        return stream;
    }
}
