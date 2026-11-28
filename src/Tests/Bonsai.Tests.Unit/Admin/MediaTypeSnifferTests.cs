using System.Text;
using Bonsai.Areas.Admin.Logic.MediaHandlers;
using Bonsai.Tests.Common;

namespace Bonsai.Tests.Unit.Admin;

/// <summary>
/// Detection of uploaded file types by their leading bytes.
/// </summary>
public class MediaTypeSnifferTests
{
    public static TheoryData<string, byte[], string> KnownSignatures => new()
    {
        { "jpeg", Bytes(0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10), "image/jpeg" },
        { "png", Bytes(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00), "image/png" },
        { "pdf", Ascii("%PDF-1.7\n"), "application/pdf" },
        { "pdf after junk", Concat(new byte[500], Ascii("%PDF-1.4")), "application/pdf" },
        { "flv", Ascii("FLV\u0001"), "video/x-flv" },
        { "ogg", Ascii("OggS\0\u0002"), "video/ogg" },
        { "mkv", Bytes(0x1A, 0x45, 0xDF, 0xA3, 0x01), "video/x-matroska" },
        { "avi", Concat(Ascii("RIFF"), Bytes(0, 0, 0, 0), Ascii("AVI LIST")), "video/x-msvideo" },
        { "mp4 isom", Iso("isom"), "video/mp4" },
        { "mp4 mp42", Iso("mp42"), "video/mp4" },
        { "quicktime ftyp", Iso("qt  "), "video/quicktime" },
        { "quicktime legacy moov", Atom("moov"), "video/quicktime" },
        { "quicktime legacy mdat", Atom("mdat"), "video/quicktime" },
        { "quicktime legacy wide", Atom("wide"), "video/quicktime" },
    };

    [Theory]
    [MemberData(nameof(KnownSignatures))]
    public void Detects_known_signatures(string name, byte[] header, string expected)
    {
        Assert.True(name.Length > 0);
        Assert.Equal(expected, MediaTypeSniffer.DetectMimeType(header));
    }

    public static TheoryData<string, byte[]> RejectedContent => new()
    {
        { "empty", [] },
        { "html", Ascii("<!DOCTYPE html><html><script>alert(1)</script></html>") },
        { "svg", Ascii("<svg xmlns=\"http://www.w3.org/2000/svg\"></svg>") },
        { "gif", Ascii("GIF89a") },
        { "riff wav", Concat(Ascii("RIFF"), Bytes(0, 0, 0, 0), Ascii("WAVEfmt ")) },
        { "heic image", Iso("heic") },
        { "avif image", Iso("avif") },
        { "m4a audio", Iso("M4A ") },
        { "canon raw", Iso("crx ") },
        { "jpeg truncated", Bytes(0xFF, 0xD8) },
        { "short ftyp", Ascii("\0\0\0\u0018ftyp") },
        { "plain text", Ascii("hello world, this is text") },
        { "zip", Bytes(0x50, 0x4B, 0x03, 0x04, 0x14, 0x00, 0x00, 0x00, 0x08, 0x00, 0x00, 0x00) },
    };

    [Theory]
    [MemberData(nameof(RejectedContent))]
    public void Returns_null_for_unsupported_content(string name, byte[] header)
    {
        Assert.True(name.Length > 0);
        Assert.Null(MediaTypeSniffer.DetectMimeType(header));
    }

    [Fact]
    public void Pdf_signature_is_found_only_within_the_given_header()
    {
        var header = Concat(new byte[MediaTypeSniffer.HeaderSize], Ascii("%PDF-1.4"));

        Assert.Null(MediaTypeSniffer.DetectMimeType(header.AsSpan(0, MediaTypeSniffer.HeaderSize)));
    }

    [Theory]
    [InlineData("1.jpg", "image/jpeg")]
    [InlineData("2.jpg", "image/jpeg")]
    [InlineData("3.jpg", "image/jpeg")]
    public void Detects_the_seed_sample_files(string file, string expected)
    {
        var path = Path.Combine(TestPaths.SeedMediaSourcePath, file);
        var bytes = File.ReadAllBytes(path);
        var header = bytes.AsSpan(0, Math.Min(bytes.Length, MediaTypeSniffer.HeaderSize));

        Assert.Equal(expected, MediaTypeSniffer.DetectMimeType(header));
    }

    [Theory]
    [InlineData("image/jpeg", ".jpg")]
    [InlineData("image/png", ".png")]
    [InlineData("application/pdf", ".pdf")]
    [InlineData("video/mp4", ".mp4")]
    [InlineData("video/quicktime", ".mov")]
    [InlineData("video/x-flv", ".flv")]
    [InlineData("video/ogg", ".ogv")]
    [InlineData("video/x-msvideo", ".avi")]
    [InlineData("video/x-matroska", ".mkv")]
    [InlineData("text/html", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void GetExtension(string mime, string expected)
    {
        Assert.Equal(expected, MediaTypeSniffer.GetExtension(mime));
    }

    [Fact]
    public void Every_detectable_type_has_an_extension()
    {
        string[] detectable = ["image/jpeg", "image/png", "application/pdf", "video/x-flv", "video/ogg", "video/x-matroska", "video/x-msvideo", "video/mp4", "video/quicktime"];

        foreach (var mime in detectable)
            Assert.NotNull(MediaTypeSniffer.GetExtension(mime));
    }

    #region Helpers

    private static byte[] Bytes(params int[] values) => values.Select(x => (byte) x).ToArray();

    private static byte[] Ascii(string text) => Encoding.Latin1.GetBytes(text);

    private static byte[] Concat(params byte[][] parts) => parts.SelectMany(x => x).ToArray();

    /// <summary>
    /// ISO base media file header: size, "ftyp", major brand, minor version.
    /// </summary>
    private static byte[] Iso(string brand) => Concat(Bytes(0, 0, 0, 0x18), Ascii("ftyp" + brand), Bytes(0, 0, 0, 0));

    /// <summary>
    /// A top-level QuickTime atom without "ftyp".
    /// </summary>
    private static byte[] Atom(string name) => Concat(Bytes(0, 0, 0, 0x08), Ascii(name), Bytes(0, 0, 0, 0));

    #endregion
}
