using Intranet.Api.Agentic.Data;
using Intranet.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Intranet.Api.Agentic;

/// <summary>
/// Every topic belongs to a project. Owners who do not have one yet get a
/// default project named <see cref="Name"/>. Existing unparented chats are
/// moved into that project (EF migration for Postgres; this helper for tests
/// and first-request lazy repair).
/// </summary>
public static class GeneralProject
{
    public const string Name = "General";
    public const string DefaultTopicTitle = "New topic";

    public static bool IsDraftTitle(string? title) =>
        string.Equals(title, DefaultTopicTitle, StringComparison.Ordinal)
        || string.Equals(title, "New chat", StringComparison.Ordinal);

    public static bool IsMissing(Guid? projectId) =>
        projectId is null || projectId.Value == Guid.Empty;

    public static async Task<AgenticProject> EnsureAsync(
        IntranetDbContext db,
        string ownerOid,
        CancellationToken cancellationToken)
    {
        var existing = await db.AgenticProjects
            .FirstOrDefaultAsync(p => p.OwnerOid == ownerOid && p.Name == Name, cancellationToken);
        if (existing is not null)
        {
            return existing;
        }

        var now = DateTimeOffset.UtcNow;
        var project = new AgenticProject
        {
            Id = Guid.NewGuid(),
            OwnerOid = ownerOid,
            Name = Name,
            Instructions = "",
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.AgenticProjects.Add(project);
        await db.SaveChangesAsync(cancellationToken);
        return project;
    }

    public static async Task<int> AssignOrphanChatsAsync(
        IntranetDbContext db,
        string? ownerOid,
        CancellationToken cancellationToken)
    {
        var query = db.AgenticChats.Where(c => c.ProjectId == null);
        if (!string.IsNullOrEmpty(ownerOid))
        {
            query = query.Where(c => c.OwnerOid == ownerOid);
        }

        var orphans = await query.ToListAsync(cancellationToken);
        if (orphans.Count == 0)
        {
            return 0;
        }

        foreach (var group in orphans.GroupBy(c => c.OwnerOid, StringComparer.Ordinal))
        {
            var project = await EnsureAsync(db, group.Key, cancellationToken);
            var now = DateTimeOffset.UtcNow;
            foreach (var chat in group)
            {
                chat.ProjectId = project.Id;
                chat.UpdatedAt = now;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return orphans.Count;
    }
}
