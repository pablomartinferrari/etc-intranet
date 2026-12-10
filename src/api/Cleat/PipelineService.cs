using Intranet.Api.Data;
using Intranet.Api.Data.Entities;
using Intranet.Api.FeatureRequests;
using Microsoft.EntityFrameworkCore;

namespace Intranet.Api.Cleat;

public sealed class PipelineService(
    CleatClient cleat,
    IntranetDbContext db,
    SalesAuditService audit,
    ILogger<PipelineService> logger)
{
    private static readonly string[] SearchStatuses = ["active", "won", "archived"];

    public async Task<PipelineDashboardDto> GetDashboardAsync(CancellationToken cancellationToken)
    {
        var pursuits = await LoadAllPursuitsAsync(cancellationToken);
        await FillMissingOpportunityFieldsAsync(pursuits, cancellationToken);

        var closeouts = await db.PursuitCloseouts
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        var byPursuit = closeouts.ToDictionary(c => c.PursuitId, StringComparer.OrdinalIgnoreCase);

        var now = DateTimeOffset.UtcNow;
        var items = new List<PipelineItemDto>(pursuits.Count);
        foreach (var pursuit in pursuits.Values.OrderBy(p => p.DeadlineDate ?? "9999"))
        {
            var (needsCloseOut, reasons) = PipelineCloseoutRules.Evaluate(pursuit, now);
            byPursuit.TryGetValue(pursuit.Id, out var row);
            if (row is not null)
            {
                needsCloseOut = false;
            }

            items.Add(new PipelineItemDto
            {
                Pursuit = pursuit,
                NeedsCloseOut = needsCloseOut,
                CloseOutReasons = needsCloseOut ? reasons : [],
                Closeout = row is null ? null : ToDto(row),
            });
        }

        var retry = items
            .Where(i => i.Closeout is { CleatusSyncedAt: null })
            .ToList();

        return new PipelineDashboardDto
        {
            Items = items,
            NeedsCloseOut = items.Where(i => i.NeedsCloseOut).ToList(),
            RetryCleatus = retry,
            Counts = Count(items),
            LastActivityFieldFound = items.Any(i => i.Pursuit.LastActivityAvailable),
            AssigneeFieldFound = items.Any(i => !string.IsNullOrWhiteSpace(i.Pursuit.Assignee)),
        };
    }

    public async Task<CloseoutResponse> CloseOutAsync(
        string pursuitId,
        CloseoutRequest request,
        FeatureRequestActor actor,
        CancellationToken cancellationToken)
    {
        if (!CleatClient.IsValidOpportunityId(pursuitId))
        {
            throw new ArgumentException("Pursuit id looks invalid.");
        }

        var outcome = request.Outcome?.Trim().ToLowerInvariant();
        var reason = string.IsNullOrWhiteSpace(request.ReasonCode) ? null : request.ReasonCode.Trim().ToLowerInvariant();
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note is { Length: > 2000 })
        {
            note = note[..2000];
        }

        var validation = CloseoutCatalog.Validate(outcome, reason, requireLostReason: true);
        if (validation is not null)
        {
            throw new ArgumentException(validation);
        }

        var now = DateTimeOffset.UtcNow;
        var entity = await db.PursuitCloseouts
            .FirstOrDefaultAsync(c => c.PursuitId == pursuitId, cancellationToken);
        if (entity is null)
        {
            entity = new PursuitCloseout
            {
                PursuitId = pursuitId,
                OpportunityId = request.OpportunityId,
                Outcome = outcome!,
                ReasonCode = reason,
                Note = note,
                CreatedAt = now,
                UpdatedAt = now,
                ClosedAt = now,
                ClosedByUserId = actor.ObjectId,
                ClosedByName = actor.Name,
                ClosedByEmail = actor.Email,
            };
            db.PursuitCloseouts.Add(entity);
        }
        else
        {
            entity.OpportunityId = request.OpportunityId ?? entity.OpportunityId;
            entity.Outcome = outcome!;
            entity.ReasonCode = reason;
            entity.Note = note;
            entity.UpdatedAt = now;
            entity.ClosedAt = now;
            entity.ClosedByUserId = actor.ObjectId ?? entity.ClosedByUserId;
            entity.ClosedByName = actor.Name ?? entity.ClosedByName;
            entity.ClosedByEmail = actor.Email ?? entity.ClosedByEmail;
            entity.CleatusSyncedAt = null;
        }

        await db.SaveChangesAsync(cancellationToken);

        string? cleatusError = null;
        string? cleatusMessage = null;
        var cleatusUpdated = false;
        try
        {
            await PatchCleatusAsync(pursuitId, outcome!, cancellationToken);
            entity.CleatusSyncedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            cleatusUpdated = true;
        }
        catch (Exception ex) when (ex is CleatNotConfiguredException or CleatUpstreamException)
        {
            logger.LogWarning(ex, "CLEATUS close-out write failed for pursuit {PursuitId}", pursuitId);
            if (ex is CleatNotConfiguredException)
            {
                cleatusError = "cleat_api_key_missing";
                cleatusMessage = CleatNotConfiguredException.UserMessage;
            }
            else
            {
                var upstream = (CleatUpstreamException)ex;
                cleatusError = upstream.ErrorCode;
                cleatusMessage = upstream.Message;
            }
        }

        db.PursuitCloseoutHistories.Add(new PursuitCloseoutHistory
        {
            PursuitId = pursuitId,
            OpportunityId = entity.OpportunityId,
            Outcome = entity.Outcome,
            ReasonCode = entity.ReasonCode,
            Note = entity.Note,
            ClosedByUserId = entity.ClosedByUserId,
            ClosedByName = entity.ClosedByName,
            ClosedByEmail = entity.ClosedByEmail,
            ClosedAt = now,
            CleatusUpdated = cleatusUpdated,
            CleatusError = Truncate(cleatusError, 500),
        });
        await db.SaveChangesAsync(cancellationToken);

        var payload = $"outcome={entity.Outcome}; reason={entity.ReasonCode}; note_len={entity.Note?.Length ?? 0}";
        await audit.RecordAsync(
            actor,
            SalesAuditService.ActionPursuitCloseout,
            SalesAuditService.EntityPursuit,
            pursuitId,
            payload,
            success: cleatusUpdated,
            cancellationToken);

        if (cleatusUpdated)
        {
            return new CloseoutResponse
            {
                CleatusUpdated = true,
                Closeout = ToDto(entity),
            };
        }

        return new CloseoutResponse
        {
            Error = cleatusError,
            Message = cleatusMessage,
            CleatusUpdated = false,
            Closeout = ToDto(entity),
        };
    }

    private async Task<Dictionary<string, PursuitDto>> LoadAllPursuitsAsync(CancellationToken cancellationToken)
    {
        var byId = new Dictionary<string, PursuitDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var status in SearchStatuses)
        {
            string? cursor = null;
            var pages = 0;
            do
            {
                var page = await cleat.SearchPipelineAsync(status, cursor, limit: 50, cancellationToken);
                foreach (var item in page.Items)
                {
                    byId[item.Id] = ApplySearchStatus(item, status);
                }

                cursor = page.HasMore ? page.NextCursor : null;
                pages++;
            }
            while (!string.IsNullOrWhiteSpace(cursor) && pages < 20);
        }

        return byId;
    }

    private static PursuitDto ApplySearchStatus(PursuitDto item, string status)
    {
        if (status == "archived" && !item.Archived)
        {
            return Copy(item, archived: true);
        }

        if (status == "won" && string.IsNullOrWhiteSpace(item.Phase) && string.IsNullOrWhiteSpace(item.Outcome))
        {
            return Copy(item, phase: "won", columnTitle: item.ColumnTitle ?? "Won", outcome: "won");
        }

        if (string.IsNullOrWhiteSpace(item.Phase) && PipelineCloseoutRules.IsWonOrLost(item.Outcome))
        {
            return Copy(item, phase: item.Outcome, columnTitle: item.ColumnTitle ?? item.Outcome);
        }

        return item;
    }

    private async Task FillMissingOpportunityFieldsAsync(
        Dictionary<string, PursuitDto> pursuits,
        CancellationToken cancellationToken)
    {
        var missing = pursuits.Values
            .Where(p =>
                !string.IsNullOrWhiteSpace(p.OpportunityId)
                && (string.IsNullOrWhiteSpace(p.DeadlineDate) || string.IsNullOrWhiteSpace(p.Agency)))
            .ToList();
        if (missing.Count == 0)
        {
            return;
        }

        using var gate = new SemaphoreSlim(5, 5);
        var inflight = new Dictionary<string, Task<OpportunityDto?>>(StringComparer.OrdinalIgnoreCase);

        Task<OpportunityDto?> LoadOpportunity(string opportunityId)
        {
            lock (inflight)
            {
                if (inflight.TryGetValue(opportunityId, out var existing))
                {
                    return existing;
                }

                var task = LoadOpportunityOnce(opportunityId);
                inflight[opportunityId] = task;
                return task;
            }
        }

        async Task<OpportunityDto?> LoadOpportunityOnce(string opportunityId)
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                return await cleat.GetOpportunityAsync(opportunityId, cancellationToken);
            }
            catch (CleatUpstreamException ex)
            {
                logger.LogWarning(
                    "Could not join opportunity {OpportunityId}: {Code}",
                    opportunityId,
                    ex.ErrorCode);
                return null;
            }
            finally
            {
                gate.Release();
            }
        }

        var updates = new List<(string Id, PursuitDto Updated)>();
        var tasks = missing.Select(async pursuit =>
        {
            var opportunity = await LoadOpportunity(pursuit.OpportunityId!);
            if (opportunity is null)
            {
                return;
            }

            lock (updates)
            {
                updates.Add((pursuit.Id, MergeOpportunity(pursuit, opportunity)));
            }
        });

        await Task.WhenAll(tasks);
        foreach (var (id, updated) in updates)
        {
            pursuits[id] = updated;
        }
    }

    private static PursuitDto MergeOpportunity(PursuitDto pursuit, OpportunityDto opportunity) =>
        Copy(
            pursuit,
            opportunityId: pursuit.OpportunityId ?? opportunity.Id,
            title: pursuit.Title ?? opportunity.Title,
            agency: pursuit.Agency ?? opportunity.Agency,
            deadlineDate: pursuit.DeadlineDate ?? opportunity.DeadlineDate,
            postedDate: pursuit.PostedDate ?? opportunity.PostedDate,
            solicitationNumber: pursuit.SolicitationNumber ?? opportunity.SolicitationNumber,
            naics: pursuit.Naics ?? opportunity.Naics,
            setAside: pursuit.SetAside ?? opportunity.SetAside,
            summary: pursuit.Summary ?? opportunity.Summary,
            overview: pursuit.Overview ?? opportunity.Overview,
            description: pursuit.Description ?? opportunity.Description,
            cleatusUrl: pursuit.CleatusUrl ?? opportunity.CleatusUrl,
            sourceUrl: pursuit.SourceUrl ?? opportunity.SourceUrl);

    private async Task PatchCleatusAsync(string pursuitId, string outcome, CancellationToken cancellationToken)
    {
        switch (outcome)
        {
            case CloseoutCatalog.OutcomeWon:
                await cleat.UpdatePursuitAsync(
                    pursuitId,
                    columnId: await ResolveColumnIdAsync("Won", cancellationToken),
                    archived: null,
                    cancellationToken);
                break;
            case CloseoutCatalog.OutcomeLost:
                await cleat.UpdatePursuitAsync(
                    pursuitId,
                    columnId: await ResolveColumnIdAsync("Lost", cancellationToken),
                    archived: null,
                    cancellationToken);
                break;
            default:
                await cleat.UpdatePursuitAsync(pursuitId, columnId: null, archived: true, cancellationToken);
                break;
        }
    }

    private async Task<string> ResolveColumnIdAsync(string title, CancellationToken cancellationToken)
    {
        try
        {
            var columns = await cleat.GetPipelineColumnsAsync(cancellationToken);
            var match = columns.FirstOrDefault(column =>
                string.Equals(column.Title, title, StringComparison.OrdinalIgnoreCase));
            return match?.Id ?? title;
        }
        catch (CleatUpstreamException ex)
        {
            logger.LogWarning(ex, "Could not list CLEATUS pipeline columns; sending title {Title}", title);
            return title;
        }
    }

    private static PipelineCountsDto Count(IReadOnlyList<PipelineItemDto> items)
    {
        int triage = 0, preparing = 0, submitted = 0, won = 0, lost = 0, archived = 0, other = 0;
        foreach (var item in items)
        {
            if (item.Pursuit.Archived)
            {
                archived++;
                continue;
            }

            var stage = PipelineCloseoutRules.Normalize(item.Pursuit.Phase)
                ?? PipelineCloseoutRules.Normalize(item.Pursuit.ColumnTitle)
                ?? PipelineCloseoutRules.Normalize(item.Pursuit.Outcome);
            switch (stage)
            {
                case "triage":
                    triage++;
                    break;
                case "preparing":
                    preparing++;
                    break;
                case "submitted":
                    submitted++;
                    break;
                case "won":
                    won++;
                    break;
                case "lost":
                    lost++;
                    break;
                default:
                    other++;
                    break;
            }
        }

        return new PipelineCountsDto
        {
            Triage = triage,
            Preparing = preparing,
            Submitted = submitted,
            Won = won,
            Lost = lost,
            Archived = archived,
            Other = other,
            Total = items.Count,
        };
    }

    private static CloseoutDto ToDto(PursuitCloseout row) => new()
    {
        PursuitId = row.PursuitId,
        OpportunityId = row.OpportunityId,
        Outcome = row.Outcome,
        ReasonCode = row.ReasonCode,
        Note = row.Note,
        UpdatedAt = row.UpdatedAt,
        CleatusSyncedAt = row.CleatusSyncedAt,
        ClosedByUserId = row.ClosedByUserId,
        ClosedByName = row.ClosedByName,
        ClosedByEmail = row.ClosedByEmail,
        ClosedAt = row.ClosedAt,
    };

    private static PursuitDto Copy(
        PursuitDto item,
        string? opportunityId = null,
        string? title = null,
        string? agency = null,
        string? phase = null,
        string? columnTitle = null,
        bool? archived = null,
        string? deadlineDate = null,
        string? postedDate = null,
        string? solicitationNumber = null,
        string? naics = null,
        string? setAside = null,
        string? summary = null,
        string? overview = null,
        string? description = null,
        string? outcome = null,
        string? cleatusUrl = null,
        string? sourceUrl = null) =>
        new()
        {
            Id = item.Id,
            OpportunityId = opportunityId ?? item.OpportunityId,
            Title = title ?? item.Title,
            Agency = agency ?? item.Agency,
            Phase = phase ?? item.Phase,
            ColumnTitle = columnTitle ?? item.ColumnTitle,
            Archived = archived ?? item.Archived,
            Favorite = item.Favorite,
            DeadlineDate = deadlineDate ?? item.DeadlineDate,
            PostedDate = postedDate ?? item.PostedDate,
            SolicitationNumber = solicitationNumber ?? item.SolicitationNumber,
            Naics = naics ?? item.Naics,
            SetAside = setAside ?? item.SetAside,
            Summary = summary ?? item.Summary,
            Overview = overview ?? item.Overview,
            Description = description ?? item.Description,
            Assignee = item.Assignee,
            Outcome = outcome ?? item.Outcome,
            CreatedAt = item.CreatedAt,
            LastActivityAt = item.LastActivityAt,
            LastActivityAvailable = item.LastActivityAvailable,
            CleatusUrl = cleatusUrl ?? item.CleatusUrl,
            SourceUrl = sourceUrl ?? item.SourceUrl,
        };

    private static string? Truncate(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? value : value.Length <= max ? value : value[..max];
}
