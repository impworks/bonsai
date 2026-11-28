using System.Diagnostics;
using System.Globalization;
using Bonsai.Areas.Admin.Logic.MediaHandlers;
using Bonsai.Areas.Front.Logic;
using Bonsai.Code.DomainModel.Media;
using Bonsai.Code.Services.Jobs;
using Bonsai.Data.Models;
using Bonsai.Tests.Common;
using Microsoft.EntityFrameworkCore;
using SixLabors.ImageSharp;

namespace Bonsai.Tests.Integration.Video;

/// <summary>
/// MediaEncoderJob with the real ffmpeg / ffprobe binaries.
/// </summary>
[Trait("Category", "Integration")]
[Trait("Requires", "ffmpeg")]
public class MediaEncoderTests
{
    private static readonly MediaSize[] ThumbnailSizes = [MediaSize.Small, MediaSize.Medium, MediaSize.Large];

    [Fact]
    public async Task Encodes_non_mp4_video_to_mp4_with_thumbnails()
    {
        var ffprobe = RequireTools();
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);

        // the seed video is an MP4 stream; ffmpeg detects the container by content, so a ".mov" copy
        // is a valid non-mp4 upload that forces a real transcode
        var key = "vid" + Guid.NewGuid().ToString("N")[..8];
        var inputPath = Path.Combine(ts.MediaPath, key + ".mov");
        File.Copy(Path.Combine(TestPaths.SeedMediaSourcePath, "1.mp4"), inputPath);
        var mediaId = await AddVideoAsync(ts, key, "~/media/" + key + ".mov", "video/quicktime");

        await ((IJob) ts.Get<MediaEncoderJob>()).ExecuteAsync(mediaId, ct);

        var mp4Path = Path.Combine(ts.MediaPath, key + ".mp4");
        Assert.True(File.Exists(mp4Path), "The encoded .mp4 must exist.");
        Assert.False(File.Exists(inputPath), "The original upload must be deleted after encoding.");
        Assert.True(GetDuration(ffprobe, mp4Path) > 0, "ffprobe must report a positive duration for the encoded file.");

        await AssertThumbnailsAsync(mp4Path);
        Assert.False(File.Exists(Path.ChangeExtension(mp4Path, ".jpg")), "The intermediate screenshot must be removed.");

        await using var db = ts.Database.CreateContext();
        var media = await db.Media.SingleAsync(x => x.Id == mediaId, ct);
        Assert.True(media.IsProcessed);
        Assert.Equal("~/media/" + key + ".mp4", media.FilePath);
    }

    [Fact]
    public async Task Mp4_upload_is_not_reencoded_but_gets_thumbnails()
    {
        RequireTools();
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);

        var key = "vid" + Guid.NewGuid().ToString("N")[..8];
        var path = Path.Combine(ts.MediaPath, key + ".mp4");
        File.Copy(Path.Combine(TestPaths.SeedMediaSourcePath, "1.mp4"), path);
        var originalBytes = await File.ReadAllBytesAsync(path, ct);
        var mediaId = await AddVideoAsync(ts, key, "~/media/" + key + ".mp4", "video/mp4");

        await ((IJob) ts.Get<MediaEncoderJob>()).ExecuteAsync(mediaId, ct);

        Assert.True(File.Exists(path));
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(path, ct));
        await AssertThumbnailsAsync(path);

        await using var db = ts.Database.CreateContext();
        var media = await db.Media.SingleAsync(x => x.Id == mediaId, ct);
        Assert.True(media.IsProcessed);
        Assert.Equal("~/media/" + key + ".mp4", media.FilePath);
    }

    [Fact(Skip = "BUG: MediaEncoderJob ignores the ffmpeg exit code (ProcessHelper.InvokeAsync returns it but nobody checks it) and calls File.Delete(inputPath) unconditionally, so an upload ffmpeg cannot decode is deleted from disk while the job then fails on the missing screenshot: the original file is lost and the Media row stays IsProcessed=false pointing at a deleted file.")]
    public async Task Undecodable_upload_is_not_deleted_when_encoding_fails()
    {
        RequireTools();
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);

        var key = "vid" + Guid.NewGuid().ToString("N")[..8];
        var inputPath = Path.Combine(ts.MediaPath, key + ".avi");
        var garbage = new byte[64 * 1024];
        new Random(42).NextBytes(garbage);
        await File.WriteAllBytesAsync(inputPath, garbage, ct);
        var mediaId = await AddVideoAsync(ts, key, "~/media/" + key + ".avi", "video/x-msvideo");

        await Assert.ThrowsAnyAsync<Exception>(() => ((IJob) ts.Get<MediaEncoderJob>()).ExecuteAsync(mediaId, ct));

        Assert.True(File.Exists(inputPath), "The original upload must be kept when ffmpeg fails.");
    }

    #region Helpers

    /// <summary>
    /// Requires ffmpeg and ffprobe, returns the ffprobe path.
    /// </summary>
    private static string RequireTools()
    {
        ExternalTools.Require(ExternalTools.Ffmpeg);
        return ExternalTools.Require(ExternalTools.Ffprobe);
    }

    private static async Task<Guid> AddVideoAsync(TestServices ts, string key, string filePath, string mime)
    {
        var media = new Bonsai.Data.Models.Media
        {
            Id = Guid.NewGuid(),
            Key = key,
            Type = MediaType.Video,
            MimeType = mime,
            FilePath = filePath,
            Title = "Test video " + key,
            NormalizedTitle = ("Test video " + key).ToUpperInvariant(),
            UploadDate = DateTimeOffset.Now,
            IsProcessed = false
        };

        await using var db = ts.Database.CreateContext();
        db.Media.Add(media);
        await db.SaveChangesAsync();
        return media.Id;
    }

    private static async Task AssertThumbnailsAsync(string videoPath)
    {
        // the job takes the screenshot as "<key>.jpg" and derives the sized names from it
        var screenPath = Path.ChangeExtension(videoPath, ".jpg");
        foreach (var size in ThumbnailSizes)
        {
            var thumb = MediaPresenterService.GetSizedMediaPath(screenPath, size);
            Assert.True(File.Exists(thumb), $"Thumbnail {size} must exist: {thumb}");

            var info = await Image.IdentifyAsync(thumb);
            Assert.True(info.Width > 0 && info.Height > 0, $"Thumbnail {size} must be a valid image.");

            if (size == MediaSize.Small)
                Assert.True(info.Width <= 200 && info.Height <= 200, $"Small thumbnail is {info.Width}x{info.Height}.");
        }

        // the front end derives the same names from the stored FilePath
        Assert.EndsWith(".sm.jpg", MediaPresenterService.GetSizedMediaPath(videoPath, MediaSize.Small));
    }

    private static double GetDuration(string ffprobe, string path)
    {
        var psi = new ProcessStartInfo(ffprobe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in new[] { "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", path })
            psi.ArgumentList.Add(arg);

        using var proc = Process.Start(psi)!;
        var output = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit();

        Assert.Equal(0, proc.ExitCode);
        return double.Parse(output.Trim(), CultureInfo.InvariantCulture);
    }

    #endregion
}
