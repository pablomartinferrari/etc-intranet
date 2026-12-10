namespace Intranet.Api.Data.Entities;

public class SalesTestBenchRun
{
    public long Id { get; set; }

    public string? UserId { get; set; }

    public string? UserName { get; set; }

    public string? UserEmail { get; set; }

    public required string RequestText { get; set; }

    public required string VariationsJson { get; set; }

    public string? SummaryJson { get; set; }

    public int VariationCount { get; set; }

    public int CombinedCount { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
