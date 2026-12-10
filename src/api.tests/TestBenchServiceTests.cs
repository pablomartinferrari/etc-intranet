using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Intranet.Api.Cleat;
using Intranet.Api.Data;
using Intranet.Api.KnowledgeBase.Options;
using Intranet.Api.KnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Intranet.Api.Tests;

public class TestBenchServiceTests
{
    [Fact]
    public void DropsUnknownNaicsAndStateCodes()
    {
        var (naics, naicsWarnings) = TestBenchFilterParser.SanitizeNaics("541620,12,ABC,541330");
        Assert.Equal("541620,541330", naics);
        Assert.Contains(naicsWarnings, w => w.Contains("12", StringComparison.Ordinal));
        Assert.Contains(naicsWarnings, w => w.Contains("ABC", StringComparison.Ordinal));

        var (states, stateWarnings) = TestBenchFilterParser.SanitizeStates("FL, ZZ, ga");
        Assert.Equal("FL,GA", states);
        Assert.Contains(stateWarnings, w => w.Contains("ZZ", StringComparison.Ordinal));
    }

    [Fact]
    public void ParseLlmJsonAcceptsFencesAndDropsUnknownFilterKeys()
    {
        var json = """
            ```json
            {
              "variations": [
                {
                  "label": "Navy FL/GA",
                  "rationale": "Coastal Navy asbestos work",
                  "extra": "nope",
                  "filters": {
                    "query": "asbestos OR lead",
                    "states": "FL,GA",
                    "naics_codes": ["562910"],
                    "notice_type": "solicitation",
                    "min_score": 70,
                    "contract_sources": "sam",
                    "sort_by": "match_score"
                  }
                }
              ]
            }
            ```
            """;

        var (variations, warnings) = TestBenchFilterParser.ParseLlmJson(json, take: 3);
        var item = Assert.Single(variations);
        Assert.Equal("Navy FL/GA", item.Label);
        Assert.Equal("asbestos OR lead", item.Filters.Query);
        Assert.Equal("FL,GA", item.Filters.States);
        Assert.Equal("562910", item.Filters.NaicsCodes);
        Assert.Equal("solicitation", item.Filters.NoticeType);
        Assert.Equal(70, item.Filters.MinScore);
        Assert.Null(item.Filters.Status);
        Assert.Contains(item.Warnings, w => w.Contains("contract_sources", StringComparison.Ordinal));
        Assert.Contains(item.Warnings, w => w.Contains("sort_by", StringComparison.Ordinal));
        Assert.Contains(warnings.Concat(item.Warnings), w => w.Contains("extra", StringComparison.Ordinal));
    }

    [Fact]
    public void OverlapCountsSharedAndUniqueHits()
    {
        var variations = new[]
        {
            new TestBenchVariationDto { Label = "A", Filters = new TestBenchFilterDto() },
            new TestBenchVariationDto { Label = "B", Filters = new TestBenchFilterDto() },
            new TestBenchVariationDto { Label = "C", Filters = new TestBenchFilterDto() },
        };
        var pages = new IReadOnlyList<OpportunityDto>[]
        {
            [Opp("1", 90), Opp("2", 80)],
            [Opp("2", 80), Opp("3", 70)],
            [Opp("3", 70), Opp("4", 60)],
        };

        var result = TestBenchOverlap.Build(variations, pages);

        Assert.Equal(1, result.Overlap[0][1]);
        Assert.Equal(0, result.Overlap[0][2]);
        Assert.Equal(["1"], result.Variations[0].UniqueIds);
        Assert.Empty(result.Variations[1].UniqueIds);
        Assert.Equal(["4"], result.Variations[2].UniqueIds);
        Assert.Equal(4, result.CombinedCount);
        var shared = Assert.Single(result.Combined, hit => hit.Opportunity.Id == "2");
        Assert.Equal([0, 1], shared.VariationIndexes);
        Assert.Equal(85, result.Variations[0].AvgScore);
        Assert.Equal(85, result.Variations[0].MedianScore);
        Assert.Equal(65, result.Variations[2].MedianScore);
    }

    [Fact]
    public void MapsWorkflowRunIdFromOpenApiPostShape()
    {
        using var document = JsonDocument.Parse(
            """{"run_id":"run_1","status":"queued","view_url":"https://www.cleat.ai/app/workflows/runs/run_1"}""");
        var mapped = CleatJsonMapper.TryMapWorkflowRun(document.RootElement);
        Assert.NotNull(mapped);
        Assert.Equal("run_1", mapped!.Id);
        Assert.Equal("queued", mapped.Status);
        Assert.Equal("https://www.cleat.ai/app/workflows/runs/run_1", mapped.CleatusUrl);
    }

    [Fact]
    public async Task ProposeDoesNotCallLlmWhenFlagOff()
    {
        var hosted = new ScriptedChatClient("openai", "gpt-4o-mini", "{}");
        var service = CreateService(new CleatClientTests.QueueHandler(), CreateDb(), enabled: false, hosted);

        var ex = await Assert.ThrowsAsync<TestBenchDisabledException>(
            () => service.ProposeAsync(
                new TestBenchProposeRequest { RequestText = "Navy asbestos" },
                CancellationToken.None));
        Assert.Equal("The Sales test bench is not enabled.", ex.Message);
        Assert.Equal(0, hosted.CallCount);
        Assert.Throws<TestBenchDisabledException>(() => service.GetConfig(User("oid-pat")));
    }

    [Fact]
    public async Task RunDoesNotCallCleatusWhenFlagOff()
    {
        var handler = new CleatClientTests.QueueHandler();
        var service = CreateService(handler, CreateDb(), enabled: false, new ScriptedChatClient("openai", "gpt-4o-mini", "{}"));

        await Assert.ThrowsAsync<TestBenchDisabledException>(
            () => service.RunAsync(
                new TestBenchRunRequest
                {
                    RequestText = "Navy asbestos",
                    Variations = [new TestBenchVariationDto { Label = "A", Filters = new TestBenchFilterDto { Query = "asbestos" } }],
                },
                User("oid-pat"),
                CancellationToken.None));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task ProposeValidatesLlmJsonWithMockedRouter()
    {
        var hosted = new ScriptedChatClient(
            "openai",
            "gpt-4o-mini",
            """{"variations":[{"label":"Tight","rationale":"Navy only","filters":{"query":"asbestos","agencies":"Department of the Navy","states":"FL","notice_type":"solicitation","min_score":80}}]}""");
        var service = CreateService(new CleatClientTests.QueueHandler(), CreateDb(), enabled: true, hosted);

        var result = await service.ProposeAsync(
            new TestBenchProposeRequest { RequestText = "Navy asbestos in Florida", Count = 3 },
            CancellationToken.None);

        Assert.Equal(1, hosted.CallCount);
        var item = Assert.Single(result.Variations);
        Assert.Equal("Tight", item.Label);
        Assert.Equal("Department of the Navy", item.Filters.Agencies);
        Assert.Equal("FL", item.Filters.States);
        Assert.Equal(80, item.Filters.MinScore);
        Assert.Equal("openai", result.Provider);
    }

    [Fact]
    public async Task RunExecutesEachVariationOnceAndRecordsStats()
    {
        var handler = new CleatClientTests.QueueHandler();
        handler.EnqueueJson("""{ "results": [ { "id": "contract_a", "title": "A", "match_score": 90, "view_url": "https://www.cleat.ai/app/contracts/contract_a" } ] }""");
        handler.EnqueueJson("""{ "results": [ { "id": "contract_a", "match_score": 90 }, { "id": "contract_b", "match_score": 70 } ] }""");
        await using var db = CreateDb();
        var service = CreateService(handler, db, enabled: true, new ScriptedChatClient("openai", "gpt-4o-mini", "{}"));
        var user = User("oid-pat");

        var result = await service.RunAsync(
            new TestBenchRunRequest
            {
                RequestText = "Navy asbestos or lead work in FL and GA due in 60 days",
                Variations =
                [
                    new TestBenchVariationDto
                    {
                        Label = "A",
                        Filters = new TestBenchFilterDto { Query = "asbestos", States = "FL", MinScore = 80 },
                    },
                    new TestBenchVariationDto
                    {
                        Label = "B",
                        Filters = new TestBenchFilterDto { Query = "lead", States = "GA,ZZ", NoticeType = "solicitation" },
                    },
                ],
            },
            user,
            CancellationToken.None);

        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, req => Assert.Contains("/v1/opportunities/search", req.RequestUri!.AbsolutePath, StringComparison.Ordinal));
        Assert.Contains("limit=50", handler.Requests[0].RequestUri!.Query, StringComparison.Ordinal);
        Assert.Contains("min_score=80", handler.Requests[0].RequestUri!.Query, StringComparison.Ordinal);
        Assert.Contains("notice_type=solicitation", handler.Requests[1].RequestUri!.Query, StringComparison.Ordinal);
        Assert.DoesNotContain("ZZ", handler.Requests[1].RequestUri!.Query, StringComparison.Ordinal);
        Assert.Equal(2, result.CombinedCount);
        Assert.Equal(1, result.Variations[0].Count);
        Assert.Equal(2, result.Variations[1].Count);
        Assert.Equal("https://www.cleat.ai/app/contracts/contract_a", result.Combined[0].Opportunity.CleatusUrl);
        var log = Assert.Single(await db.SalesTestBenchRuns.ToListAsync());
        Assert.Contains("Navy asbestos", log.RequestText, StringComparison.Ordinal);
        Assert.Equal(2, log.VariationCount);
        Assert.Equal(2, log.CombinedCount);
    }

    [Fact]
    public async Task WorkflowsStayDisabledEvenWhenBenchIsOn()
    {
        var handler = new CleatClientTests.QueueHandler();
        var service = CreateService(handler, CreateDb(), enabled: true, workflows: false, new ScriptedChatClient("openai", "gpt-4o-mini", "{}"));

        await Assert.ThrowsAsync<TestBenchWorkflowsDisabledException>(
            () => service.GetCreditsAsync(CancellationToken.None));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task SaveAsSavedSearchForcesEmailAlertsOff()
    {
        var handler = new CleatClientTests.QueueHandler();
        handler.EnqueueJson("""
            { "saved_search": { "id": "ss_bench", "name": "Navy FL", "filters": { "query": "asbestos", "states": "FL" }, "notifications_enabled": false } }
            """);
        await using var db = CreateDb();
        var service = CreateService(handler, db, enabled: true, new ScriptedChatClient("openai", "gpt-4o-mini", "{}"));

        var created = await service.SaveAsSavedSearchAsync(
            new SavedSearchWriteRequest
            {
                Name = "Navy FL",
                Filters = new SavedSearchFiltersDto { Query = "asbestos", States = "FL" },
                EmailAlerts = true,
                Description = "From the test bench",
                Tags = ["test-bench"],
                MinScore = 80,
            },
            User("oid-pat"),
            CancellationToken.None);

        Assert.Equal("ss_bench", created.Id);
        Assert.False(created.NotificationsEnabled);
        Assert.Equal(80, created.Meta.MinScore);
        var body = Assert.Single(handler.Bodies);
        Assert.Contains("\"notifications_enabled\":false", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunWorkflowRequiresConfirmAndWritesAudit()
    {
        var handler = new CleatClientTests.QueueHandler();
        handler.EnqueueJson("""{"run_id":"run_1","status":"queued","view_url":"https://www.cleat.ai/app/workflows/runs/run_1"}""");
        await using var db = CreateDb();
        var service = CreateService(
            handler,
            db,
            enabled: true,
            workflows: true,
            new ScriptedChatClient("openai", "gpt-4o-mini", "{}"));
        var user = User("oid-pat");

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.RunWorkflowAsync(
                "wf_1",
                new TestBenchWorkflowRunRequest { OpportunityId = "contract_a", Confirm = false },
                user,
                CancellationToken.None));
        Assert.Empty(handler.Requests);

        var run = await service.RunWorkflowAsync(
            "wf_1",
            new TestBenchWorkflowRunRequest { OpportunityId = "contract_a", Confirm = true },
            user,
            CancellationToken.None);

        Assert.Equal("run_1", run.Id);
        Assert.Equal("queued", run.Status);
        Assert.Contains("/v1/workflows/wf_1/run", handler.Requests[0].RequestUri!.AbsolutePath, StringComparison.Ordinal);
        var audit = Assert.Single(await db.SalesAuditLogs.ToListAsync());
        Assert.Equal("workflow.run", audit.Action);
        Assert.True(audit.Success);
    }

    private static TestBenchService CreateService(
        CleatClientTests.QueueHandler handler,
        IntranetDbContext db,
        bool enabled,
        ScriptedChatClient hosted,
        bool workflows = false) =>
        CreateService(handler, db, enabled, workflows, hosted);

    private static TestBenchService CreateService(
        CleatClientTests.QueueHandler handler,
        IntranetDbContext db,
        bool enabled,
        bool workflows,
        ScriptedChatClient hosted)
    {
        var client = CleatClientTests.CreateClient(handler, apiKey: "unit-test-placeholder-key");
        var ollama = new ScriptedChatClient("ollama", "llama3.1:8b", "unused");
        var router = new ChatCompletionRouter(
            ollama,
            hosted,
            new DownProbe(),
            new KnowledgeBaseFallbackOptions { ApiKey = "unit-test-placeholder-key" },
            NullLogger<ChatCompletionRouter>.Instance);
        return new TestBenchService(
            client,
            router,
            new PromptLibraryService(
                client,
                db,
                new SalesAuditService(db),
                Options.Create(new SalesOptions { EnforceRoles = false, TestBench = new() { Enabled = enabled } })),
            new SalesAuditService(db),
            db,
            Options.Create(new SalesOptions
            {
                EnforceRoles = false,
                TestBench = new SalesTestBenchOptions { Enabled = enabled, WorkflowsEnabled = workflows },
            }));
    }

    private static IntranetDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<IntranetDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new IntranetDbContext(options);
    }

    private static ClaimsPrincipal User(string oid)
    {
        var claims = new List<Claim>
        {
            new("oid", oid),
            new(ClaimTypes.Name, "Pat"),
            new(ClaimTypes.Email, "pat@etc.example"),
        };
        return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType: "test"));
    }

    private static OpportunityDto Opp(string id, double score) =>
        new() { Id = id, Title = id, Score = score, CleatusUrl = $"https://www.cleat.ai/app/contracts/{id}" };

    private sealed class ScriptedChatClient(string provider, string model, string content) : IChatCompletionClient
    {
        public string ProviderName { get; } = provider;
        public string ModelName { get; } = model;
        public int CallCount { get; private set; }

        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(content);
        }
    }

    private sealed class DownProbe : IOllamaHealthProbe
    {
        public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);

        public void Invalidate()
        {
        }
    }
}
