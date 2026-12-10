using System.Security.Claims;
using Intranet.Api.Data;
using Intranet.Api.Data.Entities;
using Intranet.Api.FeatureRequests;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Intranet.Api.Cleat;

public sealed class PromptLibraryService(
    CleatClient cleat,
    IntranetDbContext db,
    SalesAuditService audit,
    IOptions<SalesOptions> salesOptions)
{
    public const int PromptTextMax = 50_000;
    public const int TitleMax = 255;
    public const int SavedSearchNameMax = 120;

    private readonly SalesOptions _sales = salesOptions.Value;

    public async Task<PromptLibraryListDto> ListSkillsAsync(
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var remote = await LoadAllSkillsAsync(cancellationToken);
        var meta = await LoadMetaAsync(SalesPromptTypes.Skill, cancellationToken);
        var items = Reconcile(
            user,
            SalesPromptTypes.Skill,
            remote.Items.Select(skill => ToItem(skill, meta, user)).ToList(),
            meta);
        return new PromptLibraryListDto
        {
            Items = items,
            Categories = remote.Categories,
            CanCreate = PromptLibraryAccess.CanCreate(_sales, user),
        };
    }

    public async Task<PromptLibraryListDto> ListSavedSearchesAsync(
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var remote = await LoadAllSavedSearchesAsync(cancellationToken);
        var meta = await LoadMetaAsync(SalesPromptTypes.SavedSearch, cancellationToken);
        var items = Reconcile(
            user,
            SalesPromptTypes.SavedSearch,
            remote.Select(search => ToItem(search, meta, user)).ToList(),
            meta);
        return new PromptLibraryListDto
        {
            Items = items,
            CanCreate = PromptLibraryAccess.CanCreate(_sales, user),
        };
    }

    public async Task<PromptLibraryItemDto> CreateSkillAsync(
        SkillWriteRequest request,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        EnsureCanCreate(user);
        var title = RequireTitle(request.Title, TitleMax);
        var prompt = RequirePrompt(request.PromptText);
        var actor = FeatureRequestActor.FromUser(user);
        SkillDto created;
        try
        {
            created = await cleat.CreateSkillAsync(
                title,
                prompt,
                EmptyToNull(request.CategoryId),
                request.IsShared ?? true,
                cancellationToken);
            await audit.RecordAsync(
                actor,
                "skill.create",
                "skill",
                created.Id,
                $"title={title}; shared={request.IsShared ?? true}",
                success: true,
                cancellationToken);
        }
        catch (Exception ex) when (ex is CleatNotConfiguredException or CleatUpstreamException)
        {
            await audit.RecordAsync(
                actor, "skill.create", "skill", title, title, success: false, cancellationToken);
            throw;
        }

        await UpsertMetaAsync(
            SalesPromptTypes.Skill,
            created.Id,
            request.Tags,
            request.Description,
            minScore: null,
            actor,
            cancellationToken);
        return ToItem(created, await LoadMetaAsync(SalesPromptTypes.Skill, cancellationToken), user);
    }

    public async Task<PromptLibraryItemDto> UpdateSkillAsync(
        string skillId,
        SkillWriteRequest request,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var current = await FindSkillAsync(skillId, cancellationToken)
            ?? throw new KeyNotFoundException("Skill not found in CLEATUS.");
        await EnsureCanEditAsync(user, SalesPromptTypes.Skill, skillId, cancellationToken);
        var actor = FeatureRequestActor.FromUser(user);
        SkillDto updated;
        try
        {
            updated = await cleat.UpdateSkillAsync(
                skillId,
                string.IsNullOrWhiteSpace(request.Title) ? null : RequireTitle(request.Title, TitleMax),
                string.IsNullOrWhiteSpace(request.PromptText) ? null : RequirePrompt(request.PromptText),
                request.CategoryId,
                request.IsShared,
                cancellationToken);
            await audit.RecordAsync(
                actor, "skill.update", "skill", skillId, $"title={updated.Title}", success: true, cancellationToken);
        }
        catch (Exception ex) when (ex is CleatNotConfiguredException or CleatUpstreamException)
        {
            await audit.RecordAsync(actor, "skill.update", "skill", skillId, skillId, success: false, cancellationToken);
            throw;
        }

        await UpsertMetaAsync(
            SalesPromptTypes.Skill,
            skillId,
            request.Tags,
            request.Description,
            minScore: null,
            actor,
            cancellationToken);
        return ToItem(updated, await LoadMetaAsync(SalesPromptTypes.Skill, cancellationToken), user);
    }

    public async Task DeleteSkillAsync(string skillId, ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var current = await FindSkillAsync(skillId, cancellationToken);
        var meta = await FindMetaAsync(SalesPromptTypes.Skill, skillId, cancellationToken);
        await EnsureCanEditAsync(user, SalesPromptTypes.Skill, skillId, cancellationToken);
        var actor = FeatureRequestActor.FromUser(user);
        try
        {
            if (current is not null)
            {
                await cleat.DeleteSkillAsync(skillId, cancellationToken);
            }

            if (meta is not null)
            {
                db.SalesPromptMetas.Remove(meta);
                await db.SaveChangesAsync(cancellationToken);
            }

            await audit.RecordAsync(actor, "skill.delete", "skill", skillId, skillId, success: true, cancellationToken);
        }
        catch (Exception ex) when (ex is CleatNotConfiguredException or CleatUpstreamException)
        {
            await audit.RecordAsync(actor, "skill.delete", "skill", skillId, skillId, success: false, cancellationToken);
            throw;
        }
    }

    public async Task<PromptLibraryItemDto> DuplicateSkillAsync(
        string skillId,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var current = await FindSkillAsync(skillId, cancellationToken)
            ?? throw new KeyNotFoundException("Skill not found in CLEATUS.");
        var sourceMeta = await FindMetaAsync(SalesPromptTypes.Skill, skillId, cancellationToken);
        return await CreateSkillAsync(
            new SkillWriteRequest
            {
                Title = Truncate($"Copy of {current.Title ?? skillId}", TitleMax),
                PromptText = current.PromptText ?? " ",
                CategoryId = current.CategoryId,
                IsShared = current.IsShared,
                Description = sourceMeta?.Description,
                Tags = ParseTags(sourceMeta?.Tags),
            },
            user,
            cancellationToken);
    }

    public async Task<PromptLibraryItemDto> CreateSavedSearchAsync(
        SavedSearchWriteRequest request,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        EnsureCanCreate(user);
        var name = RequireTitle(request.Name, SavedSearchNameMax);
        var filters = request.Filters ?? new SavedSearchFiltersDto();
        var actor = FeatureRequestActor.FromUser(user);
        SavedSearchDto created;
        try
        {
            created = await cleat.CreateSavedSearchAsync(
                name,
                filters,
                notificationsEnabled: request.EmailAlerts,
                cancellationToken);
            await audit.RecordAsync(
                actor,
                "saved_search.create",
                "saved_search",
                created.Id,
                $"name={name}; alerts={request.EmailAlerts}",
                success: true,
                cancellationToken);
        }
        catch (Exception ex) when (ex is CleatNotConfiguredException or CleatUpstreamException)
        {
            await audit.RecordAsync(
                actor, "saved_search.create", "saved_search", name, name, success: false, cancellationToken);
            throw;
        }

        await UpsertMetaAsync(
            SalesPromptTypes.SavedSearch,
            created.Id,
            request.Tags,
            request.Description,
            request.MinScore,
            actor,
            cancellationToken);
        return ToItem(created, await LoadMetaAsync(SalesPromptTypes.SavedSearch, cancellationToken), user);
    }

    public async Task<PromptLibraryItemDto> UpdateSavedSearchAsync(
        string savedSearchId,
        SavedSearchWriteRequest request,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var current = await FindSavedSearchAsync(savedSearchId, cancellationToken)
            ?? throw new KeyNotFoundException("Saved search not found in CLEATUS.");
        await EnsureCanEditAsync(user, SalesPromptTypes.SavedSearch, savedSearchId, cancellationToken);
        var actor = FeatureRequestActor.FromUser(user);
        SavedSearchDto updated;
        try
        {
            updated = await cleat.UpdateSavedSearchAsync(
                savedSearchId,
                string.IsNullOrWhiteSpace(request.Name) ? null : RequireTitle(request.Name, SavedSearchNameMax),
                request.Filters,
                request.EmailAlerts,
                cancellationToken);
            await audit.RecordAsync(
                actor,
                "saved_search.update",
                "saved_search",
                savedSearchId,
                $"name={updated.Name}; alerts={request.EmailAlerts}",
                success: true,
                cancellationToken);
        }
        catch (Exception ex) when (ex is CleatNotConfiguredException or CleatUpstreamException)
        {
            await audit.RecordAsync(
                actor, "saved_search.update", "saved_search", savedSearchId, savedSearchId, success: false, cancellationToken);
            throw;
        }

        await UpsertMetaAsync(
            SalesPromptTypes.SavedSearch,
            savedSearchId,
            request.Tags,
            request.Description,
            request.MinScore,
            actor,
            cancellationToken);
        return ToItem(updated, await LoadMetaAsync(SalesPromptTypes.SavedSearch, cancellationToken), user);
    }

    public async Task DeleteSavedSearchAsync(
        string savedSearchId,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var current = await FindSavedSearchAsync(savedSearchId, cancellationToken);
        var meta = await FindMetaAsync(SalesPromptTypes.SavedSearch, savedSearchId, cancellationToken);
        await EnsureCanEditAsync(user, SalesPromptTypes.SavedSearch, savedSearchId, cancellationToken);
        var actor = FeatureRequestActor.FromUser(user);
        try
        {
            if (current is not null)
            {
                await cleat.DeleteSavedSearchAsync(savedSearchId, cancellationToken);
            }

            if (meta is not null)
            {
                db.SalesPromptMetas.Remove(meta);
                await db.SaveChangesAsync(cancellationToken);
            }

            await audit.RecordAsync(
                actor, "saved_search.delete", "saved_search", savedSearchId, savedSearchId, success: true, cancellationToken);
        }
        catch (Exception ex) when (ex is CleatNotConfiguredException or CleatUpstreamException)
        {
            await audit.RecordAsync(
                actor, "saved_search.delete", "saved_search", savedSearchId, savedSearchId, success: false, cancellationToken);
            throw;
        }
    }

    public async Task<PromptLibraryItemDto> DuplicateSavedSearchAsync(
        string savedSearchId,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var current = await FindSavedSearchAsync(savedSearchId, cancellationToken)
            ?? throw new KeyNotFoundException("Saved search not found in CLEATUS.");
        var sourceMeta = await FindMetaAsync(SalesPromptTypes.SavedSearch, savedSearchId, cancellationToken);
        return await CreateSavedSearchAsync(
            new SavedSearchWriteRequest
            {
                Name = Truncate($"Copy of {current.Name}", SavedSearchNameMax),
                Filters = current.Filters,
                EmailAlerts = false,
                Description = sourceMeta?.Description,
                Tags = ParseTags(sourceMeta?.Tags),
                MinScore = sourceMeta?.MinScore,
            },
            user,
            cancellationToken);
    }

    public async Task<RecommendationListDto> RunSavedSearchAsync(
        string savedSearchId,
        string? cursor,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var current = await FindSavedSearchAsync(savedSearchId, cancellationToken)
            ?? throw new KeyNotFoundException("Saved search not found in CLEATUS.");
        var meta = await FindMetaAsync(SalesPromptTypes.SavedSearch, savedSearchId, cancellationToken);
        var minScore = meta?.MinScore;
        var result = await cleat.SearchOpportunitiesAsync(
            current.Filters,
            minScore,
            limit: 20,
            cursor,
            cancellationToken);

        if (string.IsNullOrWhiteSpace(cursor))
        {
            var scores = result.Items.Select(i => i.Score).Where(s => s is not null).Select(s => s!.Value).ToList();
            var avg = scores.Count == 0 ? (double?)null : scores.Average();
            var inPipeline = result.Items.Count(i => i.InPipeline == true);
            await RecordRunAsync(meta, savedSearchId, result.Items.Count, avg, inPipeline, cancellationToken);
        }

        return result;
    }

    private async Task RecordRunAsync(
        SalesPromptMeta? meta,
        string savedSearchId,
        int resultCount,
        double? avgScore,
        int inPipelineCount,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        if (meta is null)
        {
            meta = new SalesPromptMeta
            {
                CleatusId = savedSearchId,
                Type = SalesPromptTypes.SavedSearch,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.SalesPromptMetas.Add(meta);
        }

        meta.RunCount += 1;
        meta.LastRunAt = now;
        meta.LastResultCount = resultCount;
        meta.LastAvgScore = avgScore;
        meta.LastInPipelineCount = inPipelineCount;
        if (avgScore is not null)
        {
            meta.AvgScore = meta.AvgScore is null
                ? avgScore
                : ((meta.AvgScore.Value * (meta.RunCount - 1)) + avgScore.Value) / meta.RunCount;
        }

        meta.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<SkillListDto> LoadAllSkillsAsync(CancellationToken cancellationToken)
    {
        var items = new List<SkillDto>();
        IReadOnlyList<SkillCategoryDto> categories = [];
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await cleat.ListSkillsAsync(search: null, cursor, limit: 50, cancellationToken);
            if (page.Categories.Count > 0)
            {
                categories = page.Categories;
            }

            items.AddRange(page.Items);
            cursor = page.HasMore ? page.NextCursor : null;
            pages++;
        }
        while (!string.IsNullOrWhiteSpace(cursor) && pages < 20);

        return new SkillListDto { Items = items, Categories = categories, HasMore = false };
    }

    private async Task<List<SavedSearchDto>> LoadAllSavedSearchesAsync(CancellationToken cancellationToken)
    {
        var items = new List<SavedSearchDto>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await cleat.ListSavedSearchesAsync(cursor, limit: 50, cancellationToken);
            items.AddRange(page.Items);
            cursor = page.HasMore ? page.NextCursor : null;
            pages++;
        }
        while (!string.IsNullOrWhiteSpace(cursor) && pages < 20);

        return items;
    }

    private async Task<SkillDto?> FindSkillAsync(string skillId, CancellationToken cancellationToken)
    {
        var list = await LoadAllSkillsAsync(cancellationToken);
        return list.Items.FirstOrDefault(item => string.Equals(item.Id, skillId, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<SavedSearchDto?> FindSavedSearchAsync(string savedSearchId, CancellationToken cancellationToken)
    {
        var list = await LoadAllSavedSearchesAsync(cancellationToken);
        return list.FirstOrDefault(item => string.Equals(item.Id, savedSearchId, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<Dictionary<string, SalesPromptMeta>> LoadMetaAsync(string type, CancellationToken cancellationToken)
    {
        var rows = await db.SalesPromptMetas
            .Where(row => row.Type == type)
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(row => row.CleatusId, StringComparer.OrdinalIgnoreCase);
    }

    private Task<SalesPromptMeta?> FindMetaAsync(string type, string cleatusId, CancellationToken cancellationToken) =>
        db.SalesPromptMetas.FirstOrDefaultAsync(
            row => row.Type == type && row.CleatusId == cleatusId,
            cancellationToken);

    private List<PromptLibraryItemDto> Reconcile(
        ClaimsPrincipal user,
        string type,
        List<PromptLibraryItemDto> live,
        Dictionary<string, SalesPromptMeta> meta)
    {
        var known = new HashSet<string>(live.Select(i => i.Id), StringComparer.OrdinalIgnoreCase);
        foreach (var pair in meta)
        {
            if (known.Contains(pair.Key))
            {
                continue;
            }

            live.Add(new PromptLibraryItemDto
            {
                Id = pair.Value.CleatusId,
                Type = type,
                Title = pair.Value.Description,
                MissingFromCleatus = true,
                CanEdit = PromptLibraryAccess.CanEdit(_sales, user, pair.Value.CreatedByUserId),
                Meta = ToMetaDto(pair.Value),
            });
        }

        return live
            .OrderBy(item => item.MissingFromCleatus)
            .ThenBy(item => item.Title ?? item.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private PromptLibraryItemDto ToItem(
        SkillDto skill,
        Dictionary<string, SalesPromptMeta> meta,
        ClaimsPrincipal user)
    {
        meta.TryGetValue(skill.Id, out var row);
        var owned = IsOwner(user, row);
        return new PromptLibraryItemDto
        {
            Id = skill.Id,
            Type = SalesPromptTypes.Skill,
            Title = skill.Title,
            PromptText = skill.PromptText,
            CategoryId = skill.CategoryId,
            IsShared = skill.IsShared,
            IsOwnedByMe = owned,
            CleatusUrl = skill.CleatusUrl,
            CanEdit = PromptLibraryAccess.CanEdit(_sales, user, row?.CreatedByUserId),
            Meta = ToMetaDto(row),
        };
    }

    private PromptLibraryItemDto ToItem(
        SavedSearchDto search,
        Dictionary<string, SalesPromptMeta> meta,
        ClaimsPrincipal user)
    {
        meta.TryGetValue(search.Id, out var row);
        var owned = IsOwner(user, row);
        return new PromptLibraryItemDto
        {
            Id = search.Id,
            Type = SalesPromptTypes.SavedSearch,
            Title = search.Name,
            Filters = search.Filters,
            NotificationsEnabled = search.NotificationsEnabled,
            DeliveryCadence = search.DeliveryCadence,
            CleatusUrl = search.CleatusUrl,
            IsOwnedByMe = owned,
            CanEdit = PromptLibraryAccess.CanEdit(_sales, user, row?.CreatedByUserId),
            Meta = ToMetaDto(row),
        };
    }

    private static bool IsOwner(ClaimsPrincipal user, SalesPromptMeta? row)
    {
        if (row is null || string.IsNullOrWhiteSpace(row.CreatedByUserId))
        {
            return false;
        }

        var actor = FeatureRequestActor.FromUser(user);
        return !string.IsNullOrWhiteSpace(actor.ObjectId)
            && string.Equals(row.CreatedByUserId, actor.ObjectId, StringComparison.OrdinalIgnoreCase);
    }

    private static PromptMetaDto ToMetaDto(SalesPromptMeta? row) =>
        row is null
            ? new PromptMetaDto()
            : new PromptMetaDto
            {
                Tags = ParseTags(row.Tags),
                Description = row.Description,
                MinScore = row.MinScore,
                CreatedByUserId = row.CreatedByUserId,
                CreatedByName = row.CreatedByName,
                CreatedByEmail = row.CreatedByEmail,
                UpdatedByUserId = row.UpdatedByUserId,
                UpdatedByName = row.UpdatedByName,
                UpdatedByEmail = row.UpdatedByEmail,
                CreatedAt = row.CreatedAt,
                UpdatedAt = row.UpdatedAt,
                RunCount = row.RunCount,
                LastRunAt = row.LastRunAt,
                LastResultCount = row.LastResultCount,
                LastAvgScore = row.LastAvgScore,
                AvgScore = row.AvgScore,
                LastInPipelineCount = row.LastInPipelineCount,
            };

    private async Task UpsertMetaAsync(
        string type,
        string cleatusId,
        IReadOnlyList<string>? tags,
        string? description,
        double? minScore,
        FeatureRequestActor actor,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var row = await FindMetaAsync(type, cleatusId, cancellationToken);
        var tagText = SerializeTags(tags);
        var note = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (note is { Length: > 2000 })
        {
            note = note[..2000];
        }

        if (row is null)
        {
            row = new SalesPromptMeta
            {
                CleatusId = cleatusId,
                Type = type,
                Tags = tagText,
                Description = note,
                MinScore = minScore,
                CreatedByUserId = actor.ObjectId,
                CreatedByName = actor.Name,
                CreatedByEmail = actor.Email,
                UpdatedByUserId = actor.ObjectId,
                UpdatedByName = actor.Name,
                UpdatedByEmail = actor.Email,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.SalesPromptMetas.Add(row);
        }
        else
        {
            if (tags is not null)
            {
                row.Tags = tagText;
            }

            if (description is not null)
            {
                row.Description = note;
            }

            if (minScore is not null || type == SalesPromptTypes.SavedSearch)
            {
                row.MinScore = minScore;
            }

            row.UpdatedByUserId = actor.ObjectId ?? row.UpdatedByUserId;
            row.UpdatedByName = actor.Name ?? row.UpdatedByName;
            row.UpdatedByEmail = actor.Email ?? row.UpdatedByEmail;
            row.UpdatedAt = now;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private void EnsureCanCreate(ClaimsPrincipal user)
    {
        if (!PromptLibraryAccess.CanCreate(_sales, user))
        {
            throw new PromptLibraryForbiddenException();
        }
    }

    private async Task EnsureCanEditAsync(
        ClaimsPrincipal user,
        string type,
        string cleatusId,
        CancellationToken cancellationToken)
    {
        var meta = await FindMetaAsync(type, cleatusId, cancellationToken);
        if (!PromptLibraryAccess.CanEdit(_sales, user, meta?.CreatedByUserId))
        {
            throw new PromptLibraryForbiddenException();
        }
    }

    private static string RequireTitle(string? title, int max)
    {
        var value = title?.Trim() ?? "";
        if (value.Length == 0)
        {
            throw new ArgumentException("A name is required.");
        }

        return Truncate(value, max);
    }

    private static string RequirePrompt(string? prompt)
    {
        var value = prompt?.Trim() ?? "";
        if (value.Length == 0)
        {
            throw new ArgumentException("Prompt text is required.");
        }

        if (value.Length > PromptTextMax)
        {
            throw new ArgumentException($"Prompt text must be {PromptTextMax} characters or fewer.");
        }

        return value;
    }

    private static string? EmptyToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max];

    public static IReadOnlyList<string> ParseTags(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        return raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(tag => tag.ToLowerInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(20)
            .ToArray();
    }

    public static string? SerializeTags(IReadOnlyList<string>? tags)
    {
        if (tags is null || tags.Count == 0)
        {
            return null;
        }

        var normalized = tags
            .Where(tag => !string.IsNullOrWhiteSpace(tag))
            .Select(tag => tag.Trim().ToLowerInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(20)
            .ToArray();
        if (normalized.Length == 0)
        {
            return null;
        }

        var joined = string.Join(",", normalized);
        return joined.Length <= 500 ? joined : joined[..500];
    }
}
