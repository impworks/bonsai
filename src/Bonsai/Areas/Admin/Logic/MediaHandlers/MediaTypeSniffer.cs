using System;
using System.Collections.Generic;

namespace Bonsai.Areas.Admin.Logic.MediaHandlers;

/// <summary>
/// Detects the actual type of an uploaded file from its leading bytes ("magic numbers").
/// The file name and the client-provided MIME type are not trusted: otherwise a file with arbitrary content
/// (e.g. HTML) could be stored with an arbitrary extension and served from the site's origin.
/// </summary>
public static class MediaTypeSniffer
{
    /// <summary>
    /// Number of leading bytes required for detection.
    /// The PDF signature is allowed anywhere within the first 1024 bytes.
    /// </summary>
    public const int HeaderSize = 1024;

    /// <summary>
    /// Canonical file extensions for the detected MIME types.
    /// </summary>
    private static readonly Dictionary<string, string> Extensions = new()
    {
        ["image/jpeg"] = ".jpg",
        ["image/png"] = ".png",
        ["application/pdf"] = ".pdf",
        ["video/mp4"] = ".mp4",
        ["video/quicktime"] = ".mov",
        ["video/x-flv"] = ".flv",
        ["video/ogg"] = ".ogv",
        ["video/x-msvideo"] = ".avi",
        ["video/x-matroska"] = ".mkv",
    };

    /// <summary>
    /// ISO base media brands that are not videos (HEIF/AVIF images, audio, camera RAW).
    /// </summary>
    private static readonly HashSet<string> NonVideoBrands =
    [
        "heic", "heix", "hevc", "hevx", "heim", "heis", "hevm", "hevs",
        "mif1", "msf1", "avif", "avis", "M4A ", "M4B ", "M4P ", "crx "
    ];

    /// <summary>
    /// Top-level atoms that legacy QuickTime files (without "ftyp") start with.
    /// </summary>
    private static readonly HashSet<string> QuickTimeAtoms = ["moov", "mdat", "wide", "free", "skip", "pnot"];

    /// <summary>
    /// Returns the MIME type of the file, or null if the content is not recognized.
    /// </summary>
    public static string DetectMimeType(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith((ReadOnlySpan<byte>) [0xFF, 0xD8, 0xFF]))
            return "image/jpeg";

        if (header.StartsWith((ReadOnlySpan<byte>) [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
            return "image/png";

        if (header.IndexOf("%PDF-"u8) >= 0)
            return "application/pdf";

        if (header.StartsWith("FLV"u8))
            return "video/x-flv";

        if (header.StartsWith("OggS"u8))
            return "video/ogg";

        if (header.StartsWith((ReadOnlySpan<byte>) [0x1A, 0x45, 0xDF, 0xA3]))
            return "video/x-matroska";

        if (header.Length >= 12 && header.StartsWith("RIFF"u8) && header.Slice(8, 4).SequenceEqual("AVI "u8))
            return "video/x-msvideo";

        if (header.Length >= 12)
        {
            var atom = GetAscii(header.Slice(4, 4));
            if (atom == "ftyp")
            {
                var brand = GetAscii(header.Slice(8, 4));
                if (NonVideoBrands.Contains(brand))
                    return null;

                return brand == "qt  " ? "video/quicktime" : "video/mp4";
            }

            if (QuickTimeAtoms.Contains(atom))
                return "video/quicktime";
        }

        return null;
    }

    /// <summary>
    /// Returns the canonical file extension (including the dot) for the MIME type.
    /// </summary>
    public static string GetExtension(string mimeType)
    {
        return mimeType != null && Extensions.TryGetValue(mimeType, out var ext) ? ext : null;
    }

    /// <summary>
    /// Converts the bytes to a string, replacing non-ASCII bytes.
    /// </summary>
    private static string GetAscii(ReadOnlySpan<byte> bytes)
    {
        var chars = new char[bytes.Length];
        for (var i = 0; i < bytes.Length; i++)
            chars[i] = bytes[i] < 128 ? (char) bytes[i] : '?';
        return new string(chars);
    }
}
