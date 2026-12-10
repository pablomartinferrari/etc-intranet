namespace Intranet.Api.Data.Entities;

public static class SalesPromptTypes
{
    public const string Skill = "skill";
    public const string SavedSearch = "saved_search";
}

public class SalesPromptMeta
{
    public int Id { get; set; }

    public required string CleatusId { get; set; }

    public required string Type { get; set; }

    public string? Tags { get; set; }

    public string? Description { get; set; }

    public double? MinScore { get; set; }

    public string? CreatedByUserId { get; set; }

    public string? CreatedByName { get; set; }

    public string? CreatedByEmail { get; set; }

    public string? UpdatedByUserId { get; set; }

    public string? UpdatedByName { get; set; }

    public string? UpdatedByEmail { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public int RunCount { get; set; }

    public DateTimeOffset? LastRunAt { get; set; }

    public int? LastResultCount { get; set; }

    public double? LastAvgScore { get; set; }

    public double? AvgScore { get; set; }

    public int? LastInPipelineCount { get; set; }
}
