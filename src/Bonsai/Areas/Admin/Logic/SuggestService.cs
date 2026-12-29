using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Bonsai.Areas.Admin.ViewModels.Common;
using Bonsai.Areas.Admin.ViewModels.Pages;
using Bonsai.Areas.Admin.ViewModels.Relations;
using Bonsai.Areas.Front.Logic;
using Bonsai.Areas.Front.ViewModels.Media;
using Bonsai.Areas.Front.ViewModels.Page;
using Bonsai.Code.DomainModel.Facts;
using Bonsai.Code.DomainModel.Facts.Models;
using Bonsai.Code.DomainModel.Media;
using Bonsai.Code.Services.Search;
using Bonsai.Code.Utils.Helpers;
using Bonsai.Data;
using Bonsai.Data.Models;
using Mapster;
using MapsterMapper;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json.Linq;

namespace Bonsai.Areas.Admin.Logic;

/// <summary>
/// Service for various lookups required by the interface.
/// </summary>
public class SuggestService
{
    public SuggestService(AppDbContext db, ISearchEngine search, IUrlHelper urlHelper, IMapper mapper)
    {
        _db = db;
        _search = search;
        _url = urlHelper;
        _mapper = mapper;
    }

    private readonly AppDbContext _db;
    private readonly ISearchEngine _search;
    private readonly IUrlHelper _url;
    private readonly IMapper _mapper;

    /// <summary>
    /// Suggests pages of specified types.
    /// </summary>
    public async Task<IReadOnlyList<PageTitleExtendedVM>> SuggestPagesAsync(
        PickRequestVM<PageType> request,
        Func<IReadOnlyList<Guid>, IReadOnlyList<Guid>> extraFilter = null
    )
    {
        var search = await _search.SuggestAsync(request.Query, request.Types, 100);

        var ids = (IReadOnlyList<Guid>) search.Select(x => x.Id).ToList();

        if (extraFilter != null)
            ids = extraFilter(ids);

        var pages = await _db.Pages
                             .Where(x => ids.Contains(x.Id))
                             .ProjectToType<PageTitleExtendedVM>(_mapper.Config)
                             .ToDictionaryAsync(x => x.Id, x => x);

        // URL is global for easier usage in JSON
        foreach (var page in pages.Values)
            page.MainPhotoPath = GetFullThumbnailPath(page);

        return ids.Select(x => pages[x]).ToList();
    }

    /// <summary>
    /// Suggests pages for the relations editor.
    /// </summary>
    public async Task<IReadOnlyList<PageTitleExtendedVM>> SuggestRelationPagesAsync(RelationSuggestQueryVM request)
    {
        if (request == null)
            return null;

        var subRequest = new PickRequestVM<PageType> {Query = request.Query, Types = request.Types};

        if (request.DestinationId == null && request.SourceId == null)
            return await SuggestPagesAsync(subRequest);

        var queryRoot = _db.Relations
                           .Where(x => x.IsDeleted == false);

        var idQuery = request.DestinationId != null
            ? queryRoot.Where(x => x.DestinationId == request.DestinationId)
                       .Select(x => x.SourceId)
            : queryRoot.Where(x => x.SourceId == request.SourceId)
                       .Select(x => x.DestinationId);

        var existingIds = await idQuery.ToHashSetAsync();

        var selfId = request.DestinationId ?? request.SourceId ?? Guid.Empty;
        existingIds.Add(selfId);

        return await SuggestPagesAsync(
            new PickRequestVM<PageType> { Query = request.Query, Types = request.Types },
            ids => ids.Where(id => !existingIds.Contains(id)).ToList()
        );
    }

    /// <summary>
    /// Returns the pickable pages.
    /// </summary>
    public async Task<IReadOnlyList<PageTitleExtendedVM>> GetPickablePagesAsync(PickRequestVM<PageType> request)
    {
        var q = _db.Pages.AsQueryable();

        if (!string.IsNullOrEmpty(request.Query))
        {
            var queryNormalized = PageHelper.NormalizeTitle(request.Query);
            q = q.Where(x => x.Aliases.Any(y => y.NormalizedTitle.Contains(queryNormalized)));
        }

        if (request.Types?.Length > 0)
            q = q.Where(x => request.Types.Contains(x.Type));

        var count = Math.Clamp(request.Count ?? 100, 1, 100);
        var offset = Math.Max(request.Offset ?? 0, 0);

        var vms = await q.OrderBy(x => x.Title)
                         .Skip(offset)
                         .Take(count)
                         .ProjectToType<PageTitleExtendedVM>(_mapper.Config)
                         .ToListAsync();

        foreach (var vm in vms)
            vm.MainPhotoPath = GetFullThumbnailPath(vm);

        return vms;
    }

    /// <summary>
    /// Returns the pickable media.
    /// </summary>
    public async Task<IReadOnlyList<MediaThumbnailVM>> GetPickableMediaAsync(PickRequestVM<MediaType> request)
    {
        var q = _db.Media.AsNoTracking();

        if (!string.IsNullOrEmpty(request.Query))
        {
            var queryNormalized = PageHelper.NormalizeTitle(request.Query);
            q = q.Where(x => x.NormalizedTitle.Contains(queryNormalized));
        }

        if (request.Types?.Length > 0)
            q = q.Where(x => request.Types.Contains(x.Type));

        var count = Math.Clamp(request.Count ?? 100, 1, 100);
        var offset = Math.Max(request.Offset ?? 0, 0);

        var media = await q.OrderByDescending(x => x.UploadDate)
                           .Skip(offset)
                           .Take(count)
                           .ToListAsync();

        var vms = media.Select(x => MediaPresenterService.GetMediaThumbnail(x, MediaSize.Small)).ToList();

        foreach (var vm in vms)
            vm.ThumbnailUrl = _url.Content(vm.ThumbnailUrl);

        return vms;
    }

    /// <summary>
    /// Suggests values of a text field in a fact that are already used in other pages, most frequent first.
    /// </summary>
    public async Task<IReadOnlyList<string>> SuggestFactValuesAsync(FactSuggestQueryVM request)
    {
        const int MaxCount = 5;

        if (!IsSuggestable(request.FactKey, request.Field))
            return [];

        var query = request.Query ?? "";
        var jsonKey = $"\"{request.FactKey}\"";
        var pageFacts = await _db.Pages
                                 .Where(x => x.IsDeleted == false
                                             && x.Id != (request.PageId ?? Guid.Empty)
                                             && x.Facts.Contains(jsonKey))
                                 .Select(x => x.Facts)
                                 .ToListAsync();

        // values are filtered in memory: they are stored inside JSON, and SQLite only ignores case for ASCII
        return pageFacts.SelectMany(x => GetFactValues(x, request.FactKey, request.Field))
                        .Where(x => x.StartsWith(query, StringComparison.OrdinalIgnoreCase))
                        .GroupBy(x => x, StringComparer.OrdinalIgnoreCase)
                        .Select(x => new { Value = GetCommonSpelling(x), Count = x.Count() })
                        .OrderByDescending(x => x.Count)
                        .ThenBy(x => x.Value)
                        .Select(x => x.Value)
                        .Take(MaxCount)
                        .ToList();

        string GetCommonSpelling(IEnumerable<string> values)
        {
            return values.GroupBy(x => x)
                         .OrderByDescending(x => x.Count())
                         .ThenBy(x => x.Key)
                         .First()
                         .Key;
        }
    }

    #region Helpers

    /// <summary>
    /// Checks if the fact exists and has the specified free text field.
    /// </summary>
    private static bool IsSuggestable(string key, string field)
    {
        return !string.IsNullOrEmpty(key)
               && FactDefinitions.Definitions.Values.Any(
                   x => x.TryGetValue(key, out var def)
                        && GetSuggestableFields(def.Kind).Contains(field)
               );
    }

    /// <summary>
    /// Returns the names of free text fields in a fact of the specified kind.
    /// </summary>
    private static string[] GetSuggestableFields(Type kind)
    {
        if (kind.IsAssignableTo(typeof(StringFactModel)))
            return [nameof(StringFactModel.Value)];

        if (kind == typeof(StringListFactModel))
            return [nameof(StringListFactItem.Value)];

        if (kind == typeof(LanguageFactModel))
            return [nameof(LanguageFactItem.Name)];

        if (kind == typeof(SkillFactModel))
            return [nameof(SkillFactItem.Name)];

        if (kind == typeof(HumanNameFactModel))
            return [nameof(HumanNameFactItem.LastName), nameof(HumanNameFactItem.FirstName), nameof(HumanNameFactItem.MiddleName)];

        return [];
    }

    /// <summary>
    /// Returns all non-empty values of a field in a single or list-based fact.
    /// Repeated values are returned once (e.g. the same first name before and after marriage).
    /// </summary>
    private static IEnumerable<string> GetFactValues(string facts, string key, string field)
    {
        if (JObject.Parse(facts)[key] is not JObject fact)
            return [];

        var items = fact["Values"] is JArray list ? list.OfType<JObject>() : [fact];
        return items.Select(x => x[field]?.ToString().Trim())
                    .Where(x => !string.IsNullOrEmpty(x))
                    .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns the full path for the page's main photo.
    /// </summary>
    private string GetFullThumbnailPath(PageTitleExtendedVM page)
    {
        return _url.Content(PageHelper.GetPageImageUrl(page.Type, page.MainPhotoPath));
    }

    #endregion
}