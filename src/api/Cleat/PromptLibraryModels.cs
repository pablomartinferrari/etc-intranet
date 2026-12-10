namespace Intranet.Api.Cleat;

public sealed class SkillCategoryDto
{
    public required string Id { get; init; }
    public required string Name { get; init; }
}

public sealed class SkillDto
{
    public required string Id { get; init; }
    public string? Title { get; init; }
    public string? PromptText { get; init; }
    public string? CategoryId { get; init; }
    public bool IsShared { get; init; }
    public bool IsFavorite { get; init; }
    public bool IsOwnedByMe { get; init; }
    public string? CleatusUrl { get; init; }
}

public sealed class SkillListDto
{
    public required IReadOnlyList<SkillDto> Items { get; init; }
    public IReadOnlyList<SkillCategoryDto> Categories { get; init; } = [];
    public bool HasMore { get; init; }
    public string? NextCursor { get; init; }
}

public sealed class SavedSearchFiltersDto
{
    public string? Query { get; init; }
    public string? NaicsCodes { get; init; }
    public string? SetAsides { get; init; }
    public string? Agencies { get; init; }
    public string? States { get; init; }
    public string? ContractSources { get; init; }
    public string? PostedSince { get; init; }
    public string? DueBefore { get; init; }
    public string? Status { get; init; }
    public string? NoticeTypes { get; init; }
    public string? SortBy { get; init; }
}

public sealed class SavedSearchDto
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public SavedSearchFiltersDto Filters { get; init; } = new();
    public bool NotificationsEnabled { get; init; }
    public string? DeliveryCadence { get; init; }
    public string? CleatusUrl { get; init; }
}

public sealed class SavedSearchListDto
{
    public required IReadOnlyList<SavedSearchDto> Items { get; init; }
    public bool HasMore { get; init; }
    public string? NextCursor { get; init; }
}

public sealed class PromptMetaDto
{
    public IReadOnlyList<string> Tags { get; init; } = [];
    public string? Description { get; init; }
    public double? MinScore { get; init; }
    public string? CreatedByUserId { get; init; }
    public string? CreatedByName { get; init; }
    public string? CreatedByEmail { get; init; }
    public string? UpdatedByUserId { get; init; }
    public string? UpdatedByName { get; init; }
    public string? UpdatedByEmail { get; init; }
    public DateTimeOffset? CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    public int RunCount { get; init; }
    public DateTimeOffset? LastRunAt { get; init; }
    public int? LastResultCount { get; init; }
    public double? LastAvgScore { get; init; }
    public double? AvgScore { get; init; }
    public int? LastInPipelineCount { get; init; }
}

public sealed class PromptLibraryItemDto
{
    public required string Id { get; init; }
    public required string Type { get; init; }
    public string? Title { get; init; }
    public string? PromptText { get; init; }
    public string? CategoryId { get; init; }
    public bool IsShared { get; init; }
    public bool IsOwnedByMe { get; init; }
    public bool NotificationsEnabled { get; init; }
    public string? DeliveryCadence { get; init; }
    public SavedSearchFiltersDto? Filters { get; init; }
    public string? CleatusUrl { get; init; }
    public bool MissingFromCleatus { get; init; }
    public bool CanEdit { get; init; }
    public required PromptMetaDto Meta { get; init; }
}

public sealed class PromptLibraryListDto
{
    public required IReadOnlyList<PromptLibraryItemDto> Items { get; init; }
    public IReadOnlyList<SkillCategoryDto> Categories { get; init; } = [];
    public bool CanCreate { get; init; }
}

public sealed class SkillWriteRequest
{
    public string? Title { get; init; }
    public string? PromptText { get; init; }
    public string? CategoryId { get; init; }
    public bool? IsShared { get; init; }
    public string? Description { get; init; }
    public IReadOnlyList<string>? Tags { get; init; }
}

public sealed class SavedSearchWriteRequest
{
    public string? Name { get; init; }
    public SavedSearchFiltersDto? Filters { get; init; }
    public bool EmailAlerts { get; init; }
    public string? Description { get; init; }
    public IReadOnlyList<string>? Tags { get; init; }
    public double? MinScore { get; init; }
}

public sealed class PromptLibraryForbiddenException : Exception
{
    public PromptLibraryForbiddenException()
        : base("Sales.Write or ownership is required to change this prompt.")
    {
    }
}
