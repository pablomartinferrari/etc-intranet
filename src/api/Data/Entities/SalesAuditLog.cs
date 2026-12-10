namespace Intranet.Api.Data.Entities;

public class SalesAuditLog
{
    public long Id { get; set; }

    public string? UserId { get; set; }

    public string? UserName { get; set; }

    public string? UserEmail { get; set; }

    public required string Action { get; set; }

    public required string EntityType { get; set; }

    public required string EntityId { get; set; }

    public string? PayloadSummary { get; set; }

    public bool Success { get; set; }

    public DateTimeOffset Timestamp { get; set; }
}
