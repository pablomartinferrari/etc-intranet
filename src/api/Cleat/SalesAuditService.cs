using Intranet.Api.Data;
using Intranet.Api.Data.Entities;
using Intranet.Api.FeatureRequests;
using Microsoft.EntityFrameworkCore;

namespace Intranet.Api.Cleat;

public sealed class SalesAuditService(IntranetDbContext db)
{
    public const string ActionPursuitCloseout = "pursuit.closeout";
    public const string EntityPursuit = "pursuit";

    public async Task RecordAsync(
        FeatureRequestActor actor,
        string action,
        string entityType,
        string entityId,
        string? payloadSummary,
        bool success,
        CancellationToken cancellationToken)
    {
        var summary = payloadSummary;
        if (summary is { Length: > 500 })
        {
            summary = summary[..500];
        }

        db.SalesAuditLogs.Add(new SalesAuditLog
        {
            UserId = Truncate(actor.ObjectId, 64),
            UserName = Truncate(actor.Name, 200),
            UserEmail = Truncate(actor.Email, 320),
            Action = Truncate(action, 64) ?? action,
            EntityType = Truncate(entityType, 64) ?? entityType,
            EntityId = Truncate(entityId, 200) ?? entityId,
            PayloadSummary = summary,
            Success = success,
            Timestamp = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SalesAuditLogDto>> ListAsync(int limit, CancellationToken cancellationToken)
    {
        var take = Math.Clamp(limit, 1, 200);
        return await db.SalesAuditLogs
            .AsNoTracking()
            .OrderByDescending(row => row.Timestamp)
            .ThenByDescending(row => row.Id)
            .Take(take)
            .Select(row => new SalesAuditLogDto
            {
                Id = row.Id,
                UserId = row.UserId,
                UserName = row.UserName,
                UserEmail = row.UserEmail,
                Action = row.Action,
                EntityType = row.EntityType,
                EntityId = row.EntityId,
                PayloadSummary = row.PayloadSummary,
                Success = row.Success,
                Timestamp = row.Timestamp,
            })
            .ToListAsync(cancellationToken);
    }

    private static string? Truncate(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= max ? trimmed : trimmed[..max];
    }
}

public sealed class SalesAuditLogDto
{
    public long Id { get; init; }
    public string? UserId { get; init; }
    public string? UserName { get; init; }
    public string? UserEmail { get; init; }
    public required string Action { get; init; }
    public required string EntityType { get; init; }
    public required string EntityId { get; init; }
    public string? PayloadSummary { get; init; }
    public bool Success { get; init; }
    public DateTimeOffset Timestamp { get; init; }
}
