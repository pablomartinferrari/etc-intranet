using System.Security.Claims;
using System.Text.Json;
using Intranet.Api.Data;
using Intranet.Api.Data.Entities;
using Intranet.Api.FeatureRequests;
using Intranet.Api.KnowledgeBase.Services;
using Microsoft.Extensions.Options;

namespace Intranet.Api.Cleat;

public sealed class TestBenchService(
    CleatClient cleat,
    ChatCompletionRouter chat,
    PromptLibraryService prompts,
    SalesAuditService audit,
    IntranetDbContext db,
    IOptions<SalesOptions> salesOptions)
{
    public const int SearchPageSize = 50;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    private readonly SalesOptions _sales = salesOptions.Value;

    public bool IsEnabled => _sales.TestBench.Enabled;

    public bool WorkflowsEnabled => IsEnabled && _sales.TestBench.WorkflowsEnabled;

    public TestBenchConfigDto GetConfig(ClaimsPrincipal user)
    {
        EnsureEnabled();
        var (def, max) = VariationBounds();
        return new TestBenchConfigDto
        {
            Enabled = true,
            WorkflowsEnabled = _sales.TestBench.WorkflowsEnabled,
            DefaultVariationCount = def,
            MaxVariationCount = max,
            CanCreateSavedSearch = PromptLibraryAccess.CanCreate(_sales, user),
        };
    }

    public async Task<TestBenchProposeResponse> ProposeAsync(
        TestBenchProposeRequest request,
        CancellationToken cancellationToken)
    {
        EnsureEnabled();
        var text = TestBenchFilterParser.RequireRequestText(request.RequestText);
        var (def, max) = VariationBounds();
        var take = Math.Clamp(request.Count ?? def, 1, max);
        var today = DateTime.UtcNow.ToString("yyyy-MM-dd");
        var noticeTypes = string.Join(", ", TestBenchFilterParser.NoticeTypes);
        var system = """
            You turn a sales capture request into CLEATUS opportunity-search filters.
            Return JSON only, no markdown, in this shape:
            {"variations":[{"label":"short name","rationale":"one sentence","filters":{"query":"...","naics_codes":"541620","agencies":"...","states":"FL,GA","set_asides":"","notice_type":"solicitation","posted_since":null,"due_before":"TODAY","min_score":70,"status":"active"}}]}
            Rules:
            - Produce exactly COUNT distinct variations.
            - Allowed filter keys only: query, naics_codes, agencies, states, set_asides, notice_type, posted_since, due_before, min_score, status.
            - naics_codes: 6-digit 2022 NAICS, comma-separated.
            - states: 2-letter US codes, comma-separated.
            - notice_type: one of NOTICE_TYPES.
            - status: "active" or omit.
            - min_score: number 0-100.
            - posted_since and due_before: YYYY-MM-DD. Today is TODAY.
            - Vary query tightness, NAICS, agencies, geography, and min_score across the set.
            - Do not invent pipeline writes. This is read-only search.
            """
            .Replace("COUNT", take.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("NOTICE_TYPES", noticeTypes, StringComparison.Ordinal)
            .Replace("TODAY", today, StringComparison.Ordinal);

        ChatCompletionResult llm;
        try
        {
            llm = await chat.CompleteAsync(system, text, cancellationToken);
        }
        catch (ChatUnavailableException)
        {
            throw;
        }

        TestBenchProposeResponse parsedResponse;
        try
        {
            var parsed = TestBenchFilterParser.ParseLlmJson(llm.Content, take);
            parsedResponse = new TestBenchProposeResponse
            {
                RequestText = text,
                Variations = parsed.Variations,
                Warnings = parsed.Warnings,
                Provider = llm.Provider,
                Model = llm.Model,
            };
        }
        catch (JsonException)
        {
            throw new ArgumentException("The model did not return valid JSON for search variations.");
        }

        return parsedResponse;
    }

    public async Task<TestBenchRunResponse> RunAsync(
        TestBenchRunRequest request,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        EnsureEnabled();
        var text = TestBenchFilterParser.RequireRequestText(request.RequestText);
        var incoming = request.Variations ?? [];
        if (incoming.Count == 0)
        {
            throw new ArgumentException("Provide at least one search variation.");
        }

        var (_, max) = VariationBounds();
        var variations = incoming
            .Take(max)
            .Select((item, index) => TestBenchFilterParser.NormalizeVariation(item, index + 1))
            .ToList();

        var pages = new List<IReadOnlyList<OpportunityDto>>(variations.Count);
        foreach (var variation in variations)
        {
            var page = await cleat.SearchOpportunitiesAsync(
                TestBenchFilterParser.ToSavedSearchFilters(variation.Filters),
                variation.Filters.MinScore,
                SearchPageSize,
                cursor: null,
                cancellationToken);
            pages.Add(page.Items);
        }

        var result = TestBenchOverlap.Build(variations, pages);
        var actor = FeatureRequestActor.FromUser(user);
        var summary = JsonSerializer.Serialize(
            new
            {
                counts = result.Variations.Select(v => v.Count).ToArray(),
                avgScores = result.Variations.Select(v => v.AvgScore).ToArray(),
                combined = result.CombinedCount,
            },
            JsonOptions);
        var row = new SalesTestBenchRun
        {
            UserId = Truncate(actor.ObjectId, 64),
            UserName = Truncate(actor.Name, 200),
            UserEmail = Truncate(actor.Email, 320),
            RequestText = text,
            VariationsJson = Truncate(JsonSerializer.Serialize(variations, JsonOptions), 16_000) ?? "[]",
            SummaryJson = Truncate(summary, 8_000),
            VariationCount = variations.Count,
            CombinedCount = result.CombinedCount,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.SalesTestBenchRuns.Add(row);
        await db.SaveChangesAsync(cancellationToken);
        return new TestBenchRunResponse
        {
            RunId = row.Id,
            Variations = result.Variations,
            Overlap = result.Overlap,
            Combined = result.Combined,
            CombinedCount = result.CombinedCount,
        };
    }

    public Task<PromptLibraryItemDto> SaveAsSavedSearchAsync(
        SavedSearchWriteRequest request,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        EnsureEnabled();
        var body = new SavedSearchWriteRequest
        {
            Name = request.Name,
            Filters = request.Filters,
            EmailAlerts = false,
            Description = request.Description,
            Tags = request.Tags,
            MinScore = request.MinScore,
        };
        return prompts.CreateSavedSearchAsync(body, user, cancellationToken);
    }

    public async Task<TestBenchCreditDto> GetCreditsAsync(CancellationToken cancellationToken)
    {
        EnsureWorkflowsEnabled();
        return await cleat.GetCreditsAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<TestBenchWorkflowDto>> ListWorkflowsAsync(CancellationToken cancellationToken)
    {
        EnsureWorkflowsEnabled();
        return await cleat.ListWorkflowsAsync(cancellationToken);
    }

    public async Task<TestBenchWorkflowRunDto> RunWorkflowAsync(
        string workflowId,
        TestBenchWorkflowRunRequest request,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        EnsureWorkflowsEnabled();
        if (!request.Confirm)
        {
            throw new ArgumentException("Confirm the workflow run. It spends CLEATUS credits.");
        }

        var opportunityId = request.OpportunityId?.Trim() ?? "";
        if (!CleatClient.IsValidOpportunityId(opportunityId))
        {
            throw new ArgumentException("Select an opportunity to run the workflow against.");
        }

        var actor = FeatureRequestActor.FromUser(user);
        try
        {
            var run = await cleat.RunWorkflowAsync(workflowId, opportunityId, cancellationToken);
            await audit.RecordAsync(
                actor,
                "workflow.run",
                "workflow",
                workflowId,
                $"run={run.Id}; opportunity={opportunityId}; status={run.Status}",
                success: true,
                cancellationToken);
            return run;
        }
        catch (Exception ex) when (ex is CleatNotConfiguredException or CleatUpstreamException)
        {
            await audit.RecordAsync(
                actor,
                "workflow.run",
                "workflow",
                workflowId,
                $"opportunity={opportunityId}",
                success: false,
                cancellationToken);
            throw;
        }
    }

    public async Task<TestBenchWorkflowRunDto> GetWorkflowRunAsync(string runId, CancellationToken cancellationToken)
    {
        EnsureWorkflowsEnabled();
        return await cleat.GetWorkflowRunAsync(runId, cancellationToken);
    }

    private (int DefaultCount, int MaxCount) VariationBounds()
    {
        var max = Math.Clamp(_sales.TestBench.MaxVariationCount <= 0 ? 5 : _sales.TestBench.MaxVariationCount, 1, 5);
        var def = Math.Clamp(
            _sales.TestBench.DefaultVariationCount <= 0 ? 3 : _sales.TestBench.DefaultVariationCount,
            1,
            max);
        return (def, max);
    }

    private void EnsureEnabled()
    {
        if (!_sales.TestBench.Enabled)
        {
            throw new TestBenchDisabledException();
        }
    }

    private void EnsureWorkflowsEnabled()
    {
        EnsureEnabled();
        if (!_sales.TestBench.WorkflowsEnabled)
        {
            throw new TestBenchWorkflowsDisabledException();
        }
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
