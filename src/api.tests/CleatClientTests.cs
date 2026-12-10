using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Intranet.Api.Cleat;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Intranet.Api.Tests;

public class CleatClientTests
{
    [Fact]
    public async Task MissingApiKeyThrowsWithoutCallingHttp()
    {
        var handler = new QueueHandler();
        var client = CreateClient(handler, apiKey: null);

        var ex = await Assert.ThrowsAsync<CleatNotConfiguredException>(
            () => client.GetRecommendationsAsync(80, 10, null, CancellationToken.None));

        Assert.Contains("Cleat__ApiKey", ex.Message, StringComparison.Ordinal);
        Assert.Empty(handler.Requests);
        Assert.False(client.HasApiKey);
    }

    [Fact]
    public async Task SendsApiKeyHeaderMinScoreAndCursor()
    {
        var handler = new QueueHandler();
        handler.EnqueueJson("""{ "results": [ { "id": "contract_1", "title": "Test" } ], "has_more": true, "cursor": "c2" }""");
        var client = CreateClient(handler, apiKey: "unit-test-placeholder-key");

        var result = await client.GetRecommendationsAsync(80, 20, "c1", CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("unit-test-placeholder-key", request.Headers.GetValues("X-Api-Key").Single());
        Assert.Contains("min_score=80", request.RequestUri!.Query, StringComparison.Ordinal);
        Assert.Contains("cursor=c1", request.RequestUri.Query, StringComparison.Ordinal);
        Assert.Equal("contract_1", Assert.Single(result.Items).Id);
        Assert.True(result.HasMore);
        Assert.Equal("c2", result.NextCursor);
    }

    [Fact]
    public async Task UnauthorizedBecomesUpstreamErrorWithoutLeakingKey()
    {
        var handler = new QueueHandler();
        handler.EnqueueStatus(HttpStatusCode.Unauthorized);
        var client = CreateClient(handler, apiKey: "unit-test-placeholder-key");

        var ex = await Assert.ThrowsAsync<CleatUpstreamException>(
            () => client.GetRecommendationsAsync(80, 10, null, CancellationToken.None));

        Assert.Equal("cleat_unauthorized", ex.ErrorCode);
        Assert.DoesNotContain("unit-test-placeholder-key", ex.Message, StringComparison.Ordinal);
        Assert.Equal(502, ex.StatusCode);
    }

    [Fact]
    public async Task ExpiredKeyCodeBecomesAdminMessage()
    {
        var handler = new QueueHandler();
        handler.EnqueueJson("""{ "code": "api_key_expired", "message": "key expired" }""", HttpStatusCode.Forbidden);
        var client = CreateClient(handler, apiKey: "unit-test-placeholder-key");

        var ex = await Assert.ThrowsAsync<CleatUpstreamException>(
            () => client.GetRecommendationsAsync(80, 10, null, CancellationToken.None));

        Assert.Equal("api_key_expired", ex.ErrorCode);
        Assert.Equal("CLEATUS API key expired, renew in CLEATUS and update Key Vault", ex.Message);
    }

    [Fact]
    public async Task GetRecommendationsCachesIdenticalReads()
    {
        var handler = new QueueHandler();
        handler.EnqueueJson("""{ "results": [ { "id": "contract_1", "title": "Test" } ] }""");
        handler.EnqueueJson("""{ "results": [ { "id": "contract_should_not_see" } ] }""");
        var client = CreateClient(handler, apiKey: "unit-test-placeholder-key");

        var first = await client.GetRecommendationsAsync(80, 20, null, CancellationToken.None);
        var second = await client.GetRecommendationsAsync(80, 20, null, CancellationToken.None);

        Assert.Single(handler.Requests);
        Assert.Equal("contract_1", Assert.Single(first.Items).Id);
        Assert.Equal("contract_1", Assert.Single(second.Items).Id);
    }

    [Fact]
    public async Task Retries429HonoringRetryAfterThenSucceeds()
    {
        var handler = new QueueHandler();
        handler.EnqueueStatus(HttpStatusCode.TooManyRequests, retryAfter: TimeSpan.FromMilliseconds(1));
        handler.EnqueueJson("""{ "results": [ { "id": "contract_ok" } ] }""");
        var client = CreateClient(handler, apiKey: "unit-test-placeholder-key");

        var result = await client.GetRecommendationsAsync(70, 10, null, CancellationToken.None);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("contract_ok", Assert.Single(result.Items).Id);
        Assert.Contains("min_score=70", handler.Requests[0].RequestUri!.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Retries5xxThenThrowsTranslatedError()
    {
        var handler = new QueueHandler();
        handler.EnqueueStatus(HttpStatusCode.BadGateway);
        handler.EnqueueStatus(HttpStatusCode.BadGateway);
        handler.EnqueueStatus(HttpStatusCode.BadGateway);
        handler.EnqueueStatus(HttpStatusCode.BadGateway);
        var client = CreateClient(handler, apiKey: "unit-test-placeholder-key");

        var ex = await Assert.ThrowsAsync<CleatUpstreamException>(
            () => client.GetRecommendationsAsync(80, 10, null, CancellationToken.None));

        Assert.Equal(4, handler.Requests.Count);
        Assert.Equal(502, ex.StatusCode);
    }

    [Fact]
    public void DefaultCleatHostResolvesUnderApiPrefix()
    {
        var options = new CleatOptions { BaseUrl = "https://api.cleat.ai" };
        Assert.Equal("https://api.cleat.ai/api", options.ResolvedBaseUrl);

        options.BaseUrl = "https://api.cleat.ai/api";
        Assert.Equal("https://api.cleat.ai/api", options.ResolvedBaseUrl);
    }

    [Fact]
    public async Task CreateSavedSearchSendsNotificationsEnabledFalseByDefault()
    {
        var handler = new QueueHandler();
        handler.EnqueueJson("""{ "saved_search": { "id": "ss_1", "name": "Army", "filters": { "query": "lab" }, "notifications_enabled": false } }""");
        var client = CreateClient(handler, apiKey: "unit-test-placeholder-key");

        var created = await client.CreateSavedSearchAsync(
            "Army",
            new SavedSearchFiltersDto { Query = "lab", NoticeTypes = "solicitation,award" },
            notificationsEnabled: false,
            CancellationToken.None);

        Assert.Equal("ss_1", created.Id);
        Assert.False(created.NotificationsEnabled);
        var body = Assert.Single(handler.Bodies);
        Assert.Contains("\"notifications_enabled\":false", body, StringComparison.Ordinal);
        Assert.DoesNotContain("delivery_cadence", body, StringComparison.Ordinal);
        Assert.Contains("\"name\":\"Army\"", body, StringComparison.Ordinal);
        Assert.Contains("\"query\":\"lab\"", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateSavedSearchEnablesDailyAlertsWhenRequested()
    {
        var handler = new QueueHandler();
        handler.EnqueueJson("""{ "saved_search": { "id": "ss_2", "name": "Alert", "filters": {}, "notifications_enabled": true, "delivery_cadence": "daily" } }""");
        var client = CreateClient(handler, apiKey: "unit-test-placeholder-key");

        await client.CreateSavedSearchAsync(
            "Alert",
            new SavedSearchFiltersDto(),
            notificationsEnabled: true,
            CancellationToken.None);

        var body = Assert.Single(handler.Bodies);
        Assert.Contains("\"notifications_enabled\":true", body, StringComparison.Ordinal);
        Assert.Contains("\"delivery_cadence\":\"daily\"", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SearchOpportunitiesUsesSingularNoticeTypeMinScoreAndSkipsContractSources()
    {
        var handler = new QueueHandler();
        handler.EnqueueJson("""{ "results": [ { "id": "contract_hit", "title": "Hit", "match_score": 82 } ] }""");
        var client = CreateClient(handler, apiKey: "unit-test-placeholder-key");

        var result = await client.SearchOpportunitiesAsync(
            new SavedSearchFiltersDto
            {
                Query = "sampling",
                NoticeTypes = "solicitation,award",
                ContractSources = "sam",
                NaicsCodes = "541620",
            },
            minScore: 75,
            limit: 20,
            cursor: null,
            CancellationToken.None);

        Assert.Equal("contract_hit", Assert.Single(result.Items).Id);
        var uri = Assert.Single(handler.Requests).RequestUri!;
        Assert.Contains("/v1/opportunities/search", uri.AbsolutePath, StringComparison.Ordinal);
        Assert.Contains("notice_type=solicitation", uri.Query, StringComparison.Ordinal);
        Assert.DoesNotContain("notice_types", uri.Query, StringComparison.Ordinal);
        Assert.DoesNotContain("contract_sources", uri.Query, StringComparison.Ordinal);
        Assert.Contains("min_score=75", uri.Query, StringComparison.Ordinal);
        Assert.Contains("query=sampling", uri.Query, StringComparison.Ordinal);
        Assert.Contains("naics_codes=541620", uri.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateSkillBustsSubsequentListCache()
    {
        var handler = new QueueHandler();
        handler.EnqueueJson("""{ "results": [ { "id": "skill_old", "title": "Old", "prompt_text": "a" } ] }""");
        handler.EnqueueJson("""{ "skill": { "id": "skill_new", "title": "New", "prompt_text": "b", "is_owned_by_me": true } }""");
        handler.EnqueueJson("""{ "results": [ { "id": "skill_old" }, { "id": "skill_new" } ] }""");
        var client = CreateClient(handler, apiKey: "unit-test-placeholder-key");

        var first = await client.ListSkillsAsync(null, null, 50, CancellationToken.None);
        await client.CreateSkillAsync("New", "b", null, true, CancellationToken.None);
        var second = await client.ListSkillsAsync(null, null, 50, CancellationToken.None);

        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal("skill_old", Assert.Single(first.Items).Id);
        Assert.Equal(2, second.Items.Count);
        Assert.Equal(HttpMethod.Post, handler.Requests[1].Method);
    }

    [Fact]
    public void RejectsUnsafeOpportunityIds()
    {
        Assert.False(CleatClient.IsValidOpportunityId("../secret"));
        Assert.False(CleatClient.IsValidOpportunityId("id with spaces"));
        Assert.False(CleatClient.IsValidOpportunityId(""));
        Assert.True(CleatClient.IsValidOpportunityId("contract_abc"));
        Assert.True(CleatClient.IsValidOpportunityId("forecast_1"));
        Assert.True(CleatClient.IsValidOpportunityId("pur_xyz"));
    }

    internal static CleatClient CreateClient(HttpMessageHandler handler, string? apiKey, IMemoryCache? cache = null)
    {
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.cleat.ai/") };
        var options = Options.Create(new CleatOptions { ApiKey = apiKey, BaseUrl = "https://api.cleat.ai" });
        return new CleatClient(
            http,
            options,
            NullLogger<CleatClient>.Instance,
            cache ?? new MemoryCache(new MemoryCacheOptions()));
    }

    internal sealed class QueueHandler : HttpMessageHandler
    {
        private readonly Queue<Func<HttpResponseMessage>> _responses = new();

        public List<HttpRequestMessage> Requests { get; } = [];
        public List<string?> Bodies { get; } = [];

        public void EnqueueJson(string json, HttpStatusCode status = HttpStatusCode.OK) =>
            _responses.Enqueue(() => new HttpResponseMessage(status)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });

        public void EnqueueStatus(HttpStatusCode status, TimeSpan? retryAfter = null) =>
            _responses.Enqueue(() =>
            {
                var response = new HttpResponseMessage(status)
                {
                    Content = new StringContent("{}", Encoding.UTF8, "application/json"),
                };
                if (retryAfter is not null)
                {
                    response.Headers.RetryAfter = new RetryConditionHeaderValue(retryAfter.Value);
                }

                return response;
            });

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            Bodies.Add(request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken));
            if (_responses.Count == 0)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{}", Encoding.UTF8, "application/json"),
                };
            }

            return _responses.Dequeue()();
        }
    }
}
