using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Bonsai.Areas.Admin.Logic;
using Bonsai.Areas.Admin.ViewModels.Media;
using Bonsai.Areas.Front.Logic;
using Bonsai.Areas.Mcp.Logic.Auth;
using Bonsai.Areas.Mcp.Logic.Services;
using Bonsai.Code.Services.Config;
using Bonsai.Code.Utils.Date;
using Bonsai.Data;
using Bonsai.Data.Models;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using ModelContextProtocol.Server;

namespace Bonsai.Areas.Mcp.Logic.Tools;

/// <summary>
/// MCP tools for managing media files.
/// </summary>
[McpServerToolType]
public class MediaTools(
    MediaPresenterService mediaPresenterService,
    MediaManagerService mediaManagerService,
    McpToolAuthorizationService authService,
    McpUserContext userContext,
    MediaUploadTokenService uploadTokenService,
    BonsaiConfigService configService,
    IHttpContextAccessor httpContextAccessor,
    AppDbContext db)
{
    /// <summary>
    /// Creates a one-time upload URL for a new media file.
    /// </summary>
    [McpServerTool(Name = "create_media_upload")]
    [Description("""
        Create a one-time URL for uploading a new media file (photo, video, or PDF document). Requires Editor role.
        Supported formats: JPEG and PNG photos; MP4, MOV, AVI, MKV/WebM, FLV and OGG videos; PDF documents.
        The file type is detected from the file content, so the file name and extension do not matter.
        File contents cannot be passed through MCP: send the raw file as the body of an HTTP PUT request to the returned URL,
        e.g. `curl --fail-with-body -T "<local file path>" "<uploadUrl>"` (in PowerShell, call `curl.exe`, not the `curl` alias).
        The URL expires after a short time and can only be used once. The response of the PUT request is JSON with the new media's id and key,
        which can then be used with update_media (description, depicted people) or as mainPhotoKey in create_page/update_page.
        Videos are processed in the background: check isProcessed via read_media.
        """)]
    public async Task<CreateMediaUploadResult> CreateMediaUpload(
        [Description("File size in bytes (optional, used to reject files that exceed the server's upload limit before sending them)")] long? fileSize = null,
        [Description("Media title (optional)")] string title = null,
        [Description("Date in any of the formats: YYYY.MM.DD = precise date, YYYY.MM.?? = year and month, YYYY.??.?? = year, YYY?.YY.YY = decade, ????.MM.DD = date without year (optional, extracted from photo metadata if omitted)")] string date = null,
        [Description("Location page ID (optional)")] string locationId = null,
        [Description("Event page ID (optional)")] string eventId = null)
    {
        await authService.RequireRoleAsync(UserRole.Editor);

        var maxSize = configService.GetStaticConfig().WebServer?.MaxUploadSize;
        if (fileSize > maxSize)
            throw new ArgumentException($"The file is too large ({fileSize} bytes). Maximum upload size is {maxSize} bytes.");

        if (!string.IsNullOrEmpty(date) && FuzzyDate.TryParse(date) == null)
            throw new ArgumentException($"Invalid date: '{date}'.");

        var request = new MediaUploadRequestVM
        {
            Title = title,
            Date = date,
            Location = locationId,
            Event = eventId
        };
        var ticket = uploadTokenService.Create(userContext.UserId, request);

        var http = httpContextAccessor.HttpContext.Request;
        var url = $"{http.Scheme}://{http.Host}{http.PathBase}/mcp/upload/{ticket.Token}";

        return new CreateMediaUploadResult
        {
            UploadUrl = url,
            Method = "PUT",
            ExpiresAt = ticket.ExpiresAt,
            CurlCommand = $"curl --fail-with-body -T \"<local file path>\" \"{url}\""
        };
    }

    /// <summary>
    /// Lists media files with optional filters.
    /// </summary>
    [McpServerTool(Name = "list_media")]
    [Description("List media files (photos, videos, documents) with optional filters.")]
    public async Task<ListMediaResult> ListMedia(
        [Description("Filter by media types (comma-separated: Photo, Video, Document)")] string types = null,
        [Description("Filter by entity ID - show only media tagged with this page")] string entityId = null,
        [Description("Search query to filter by title")] string searchQuery = null,
        [Description("Field to order by (UploadDate, Date, Title, Tags)")] string orderBy = "UploadDate",
        [Description("Order descending (default: true)")] bool orderDescending = true,
        [Description("Page number for pagination (0-based, default: 0)")] int page = 0)
    {
        await authService.RequireRoleAsync(UserRole.User);

        var typesList = string.IsNullOrEmpty(types)
            ? null
            : types.Split(',')
                   .Select(t => Enum.TryParse<MediaType>(t.Trim(), true, out var mt) ? mt : (MediaType?)null)
                   .Where(t => t.HasValue)
                   .Select(t => t.Value)
                   .ToArray();

        var request = new MediaListRequestVM
        {
            Types = typesList,
            EntityId = string.IsNullOrEmpty(entityId) ? null : Guid.Parse(entityId),
            SearchQuery = searchQuery,
            OrderBy = orderBy,
            OrderDescending = orderDescending,
            Page = page
        };

        var result = await mediaManagerService.GetMediaAsync(request);

        return new ListMediaResult
        {
            Media = result.Items.Select(m => new MediaListItem
            {
                Id = m.Id,
                Key = m.Key,
                Title = m.Title,
                Type = m.Type.ToString(),
                ThumbnailPath = m.ThumbnailUrl,
                UploadDate = m.UploadDate,
                Date = m.Date?.ToString(),
                IsProcessed = m.IsProcessed
            }).ToList(),
            TotalPages = result.PageCount,
            CurrentPage = request.Page,
            EntityTitle = result.EntityTitle
        };
    }

    /// <summary>
    /// Reads media file details.
    /// </summary>
    [McpServerTool(Name = "read_media")]
    [Description("Read details of a media file by its key.")]
    public async Task<ReadMediaResult> ReadMedia(
        [Description("The media key (e.g., 'media-12345678')")] string key)
    {
        await authService.RequireRoleAsync(UserRole.User);

        var media = await mediaPresenterService.GetMediaAsync(key);

        return new ReadMediaResult
        {
            Id = media.Id,
            Type = media.Type.ToString(),
            Title = media.Title,
            Description = media.Description,
            Date = media.Date?.ToString(),
            OriginalPath = media.OriginalPath,
            PreviewPath = media.PreviewPath,
            IsProcessed = media.IsProcessed,
            Tags = media.Tags?.Select(t => new MediaTagInfo
            {
                TagId = t.TagId,
                PageId = t.Page?.Id,
                PageKey = t.Page?.Key,
                PageTitle = t.Page?.Title,
                Coordinates = t.Rect.HasValue
                    ? FormatCoordinates(t.Rect.Value.X, t.Rect.Value.Y, t.Rect.Value.Width, t.Rect.Value.Height)
                    : null
            }).ToList() ?? [],
            Location = media.Location != null
                ? new PageReference { Id = media.Location.Id ?? Guid.Empty, Key = media.Location.Key, Title = media.Location.Title }
                : null,
            Event = media.Event != null
                ? new PageReference { Id = media.Event.Id ?? Guid.Empty, Key = media.Event.Key, Title = media.Event.Title }
                : null
        };
    }

    /// <summary>
    /// Updates media metadata.
    /// </summary>
    [McpServerTool(Name = "update_media")]
    [Description("Update media metadata (title, description, date, location, event, depicted people and objects). Requires Editor role. Omitted parameters are left unchanged.")]
    public async Task<UpdateMediaResult> UpdateMedia(
        [Description("Media ID (GUID)")] string mediaId,
        [Description("New title (optional)")] string title = null,
        [Description("New description in Markdown (optional)")] string description = null,
        [Description("New date in any of the formats: YYYY.MM.DD = precise date, YYYY.MM.?? = year and month, YYYY.??.?? = year, YYY?.YY.YY = decade, ????.MM.DD = date without year (optional)")] string date = null,
        [Description("Location page ID (optional, empty string removes the location)")] string locationId = null,
        [Description("Event page ID (optional, empty string removes the event)")] string eventId = null,
        [Description("""
            Depicted people, pets and objects as a JSON array (optional). REPLACES all existing depicted tags of the media, so include the ones to keep
            (read_media returns the current tags: pass its pageId if set, otherwise its pageTitle as title). Empty array '[]' removes all depicted tags.
            Each item is either {"pageId": "<page GUID>", "coordinates": "..."} for an entity that has a page,
            or {"title": "<name>", "coordinates": "..."} for someone without a page.
            For photos, "coordinates" is required: "x;y;width;height" of the rectangle around the entity (e.g. the person's face and upper body),
            as fractions of the image width/height between 0 and 1, measured from the top-left corner, using '.' as decimal separator.
            Example: "0.25;0.1;0.2;0.35". Use "0;0;1;1" when the position is unknown or the entity occupies the whole image.
            For videos and documents, coordinates are ignored.
            """)] string depictedEntities = null)
    {
        await authService.RequireRoleAsync(UserRole.Editor);

        var id = Guid.Parse(mediaId);
        var current = await mediaManagerService.RequestUpdateAsync(id);

        if (depictedEntities != null)
            current.DepictedEntities = JsonConvert.SerializeObject(ParseDepictedEntities(depictedEntities, current.Type == MediaType.Photo));

        if (title != null)
            current.Title = title;

        if (description != null)
            current.Description = description;

        if (date != null)
            current.Date = date;

        if (locationId != null)
            current.Location = locationId == "" ? null : locationId;

        if (eventId != null)
            current.Event = eventId == "" ? null : eventId;

        await mediaManagerService.UpdateAsync(current, userContext.Principal, isAIGenerated: true);
        await db.SaveChangesAsync();

        return new UpdateMediaResult
        {
            Id = id,
            Success = true
        };
    }

    /// <summary>
    /// Parses and validates the depicted entities passed by the assistant.
    /// Invalid coordinates must not reach the database: the media page fails to render otherwise.
    /// </summary>
    private static List<MediaTagVM> ParseDepictedEntities(string json, bool requireCoordinates)
    {
        List<DepictedEntityInput> items;
        try
        {
            items = JsonConvert.DeserializeObject<List<DepictedEntityInput>>(json);
        }
        catch (JsonException ex)
        {
            throw new ArgumentException($"depictedEntities must be a JSON array: {ex.Message}");
        }

        var result = new List<MediaTagVM>();
        foreach (var (item, idx) in (items ?? []).Select((x, i) => (x, i)))
        {
            if (item == null)
                throw new ArgumentException($"depictedEntities[{idx}] is null.");

            Guid? pageId = null;
            if (!string.IsNullOrWhiteSpace(item.PageId))
            {
                if (!Guid.TryParse(item.PageId, out var parsed))
                    throw new ArgumentException($"depictedEntities[{idx}].pageId '{item.PageId}' is not a valid GUID.");
                pageId = parsed;
            }
            else if (string.IsNullOrWhiteSpace(item.Title))
            {
                throw new ArgumentException($"depictedEntities[{idx}] must have either pageId or title.");
            }

            result.Add(new MediaTagVM
            {
                PageId = pageId,
                ObjectTitle = pageId == null ? item.Title.Trim() : null,
                Coordinates = requireCoordinates ? NormalizeCoordinates(item.Coordinates, idx) : null
            });
        }

        return result;
    }

    /// <summary>
    /// Validates the "x;y;width;height" rectangle and formats it the same way as the admin UI does.
    /// </summary>
    private static string NormalizeCoordinates(string coords, int idx)
    {
        const double tolerance = 0.001;
        var error = $"depictedEntities[{idx}].coordinates '{coords}' must be \"x;y;width;height\" with fractions between 0 and 1 (e.g. \"0.25;0.1;0.2;0.35\").";

        var parts = (coords ?? "").Split(';');
        if (parts.Length != 4)
            throw new ArgumentException(error);

        var values = new double[4];
        for (var i = 0; i < 4; i++)
            if (!double.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]) || double.IsNaN(values[i]))
                throw new ArgumentException(error);

        var (x, y, w, h) = (values[0], values[1], values[2], values[3]);
        if (x < 0 || y < 0 || w <= 0 || h <= 0 || x + w > 1 + tolerance || y + h > 1 + tolerance)
            throw new ArgumentException(error);

        return FormatCoordinates(x, y, Math.Min(w, 1 - x), Math.Min(h, 1 - y));
    }

    /// <summary>
    /// Formats the rectangle as "x;y;width;height" (invariant culture, 3 decimal places).
    /// </summary>
    private static string FormatCoordinates(double x, double y, double w, double h)
    {
        return string.Join(";", new[] { x, y, w, h }.Select(v => Math.Round(v, 3).ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// A depicted entity as passed by the assistant.
    /// </summary>
    private class DepictedEntityInput
    {
        public string PageId { get; set; }
        public string Title { get; set; }
        public string Coordinates { get; set; }
    }

    /// <summary>
    /// Deletes a media file (soft delete).
    /// </summary>
    [McpServerTool(Name = "delete_media")]
    [Description("Delete a media file (soft delete, can be restored). Requires Editor role.")]
    public async Task<DeleteMediaResult> DeleteMedia(
        [Description("Media ID (GUID)")] string mediaId)
    {
        await authService.RequireRoleAsync(UserRole.Editor);

        var id = Guid.Parse(mediaId);
        await mediaManagerService.RemoveAsync(id, userContext.Principal, isAIGenerated: true);
        await db.SaveChangesAsync();

        return new DeleteMediaResult
        {
            Id = id,
            Success = true
        };
    }
}

#region Input/Result Types

public class CreateMediaUploadResult
{
    public string UploadUrl { get; set; }
    public string Method { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public string CurlCommand { get; set; }
}

public class ListMediaResult
{
    public List<MediaListItem> Media { get; set; }
    public int TotalPages { get; set; }
    public int CurrentPage { get; set; }
    public string EntityTitle { get; set; }
}

public class MediaListItem
{
    public Guid Id { get; set; }
    public string Key { get; set; }
    public string Title { get; set; }
    public string Type { get; set; }
    public string ThumbnailPath { get; set; }
    public DateTimeOffset UploadDate { get; set; }
    public string Date { get; set; }
    public bool IsProcessed { get; set; }
}

public class ReadMediaResult
{
    public Guid Id { get; set; }
    public string Type { get; set; }
    public string Title { get; set; }
    public string Description { get; set; }
    public string Date { get; set; }
    public string OriginalPath { get; set; }
    public string PreviewPath { get; set; }
    public bool IsProcessed { get; set; }
    public List<MediaTagInfo> Tags { get; set; }
    public PageReference Location { get; set; }
    public PageReference Event { get; set; }
}

public class MediaTagInfo
{
    public Guid TagId { get; set; }
    public Guid? PageId { get; set; }
    public string PageKey { get; set; }
    public string PageTitle { get; set; }
    public string Coordinates { get; set; }
}

public class PageReference
{
    public Guid Id { get; set; }
    public string Key { get; set; }
    public string Title { get; set; }
}

public class UpdateMediaResult
{
    public Guid Id { get; set; }
    public bool Success { get; set; }
}

public class DeleteMediaResult
{
    public Guid Id { get; set; }
    public bool Success { get; set; }
}

#endregion
