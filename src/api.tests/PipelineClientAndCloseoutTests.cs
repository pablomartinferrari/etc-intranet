using System.Net;
using System.Text;
using Intranet.Api.Cleat;
using Intranet.Api.Data;
using Intranet.Api.Data.Entities;
using Intranet.Api.FeatureRequests;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Intranet.Api.Tests;

public class PipelineClientAndCloseoutTests
{
    [Fact]
    public async Task PipelineSearchMissingApiKeyThrowsWithoutHttp()
    {
        var handler = new CleatClientTests.QueueHandler();
        var client = CleatClientTests.CreateClient(handler, apiKey: null);

        var ex = await Assert.ThrowsAsync<CleatNotConfiguredException>(
            () => client.SearchPipelineAsync("active", null, 20, CancellationToken.None));

        Assert.Contains("Cleat__ApiKey", ex.Message, StringComparison.Ordinal);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task UpdatePursuitSendsColumnIdNotPhase()
    {
        var handler = new CleatClientTests.QueueHandler();
        handler.EnqueueJson("{}");
        var client = CleatClientTests.CreateClient(handler, apiKey: "unit-test-placeholder-key");

        await client.UpdatePursuitAsync("pur_1", columnId: "Won", archived: null, CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Patch, request.Method);
        Assert.Equal("/v1/pursuits/pur_1", request.RequestUri!.AbsolutePath);
        var body = handler.Bodies[0]!;
        Assert.Contains("\"column_id\":\"Won\"", body.Replace(" ", string.Empty), StringComparison.Ordinal);
        Assert.DoesNotContain("phase", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CloseoutPersistsReasonWhenCleatusWriteFails()
    {
        var handler = new CleatClientTests.QueueHandler();
        var client = CleatClientTests.CreateClient(handler, apiKey: null);
        await using var db = CreateDb();
        var service = CreateService(client, db);
        var actor = new FeatureRequestActor("pat@etc.example", "oid-pat", "Pat");

        var result = await service.CloseOutAsync(
            "pur_stale",
            new CloseoutRequest { Outcome = "lost", ReasonCode = "capacity", Note = "Crew booked" },
            actor,
            CancellationToken.None);

        Assert.False(result.CleatusUpdated);
        Assert.Equal("cleat_api_key_missing", result.Error);
        Assert.Contains("Cleat__ApiKey", result.Message, StringComparison.Ordinal);
        Assert.Empty(handler.Requests);

        var stored = Assert.Single(db.PursuitCloseouts);
        Assert.Equal("pur_stale", stored.PursuitId);
        Assert.Equal("lost", stored.Outcome);
        Assert.Equal("capacity", stored.ReasonCode);
        Assert.Equal("Crew booked", stored.Note);
        Assert.Null(stored.CleatusSyncedAt);
        Assert.Equal("oid-pat", stored.ClosedByUserId);
        Assert.Equal("Pat", stored.ClosedByName);
        Assert.Equal("pat@etc.example", stored.ClosedByEmail);
        Assert.NotNull(stored.ClosedAt);

        var history = Assert.Single(db.PursuitCloseoutHistories);
        Assert.False(history.CleatusUpdated);
        Assert.Equal("cleat_api_key_missing", history.CleatusError);

        var audit = Assert.Single(db.SalesAuditLogs);
        Assert.False(audit.Success);
        Assert.Equal("pursuit.closeout", audit.Action);
        Assert.Equal("pur_stale", audit.EntityId);
    }

    [Fact]
    public async Task CloseoutLooksUpColumnIdAndMarksSynced()
    {
        var handler = new PathHandler();
        handler.OnGetColumns = () => ColumnsJson();
        handler.OnPatch = () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        var client = CleatClientTests.CreateClient(handler, apiKey: "unit-test-placeholder-key");
        await using var db = CreateDb();
        var service = CreateService(client, db);

        var result = await service.CloseOutAsync(
            "pur_win",
            new CloseoutRequest { Outcome = "won", ReasonCode = "past_performance" },
            new FeatureRequestActor("alex@etc.example", "oid-alex", "Alex"),
            CancellationToken.None);

        Assert.True(result.CleatusUpdated);
        Assert.NotNull(result.Closeout.CleatusSyncedAt);
        Assert.Equal("oid-alex", result.Closeout.ClosedByUserId);
        Assert.Contains("/v1/pipeline/columns", handler.Paths, StringComparison.Ordinal);
        Assert.Contains("\"column_id\":\"col_won\"", handler.LastPatchBody!.Replace(" ", string.Empty), StringComparison.Ordinal);
        Assert.Equal("won", Assert.Single(db.PursuitCloseouts).Outcome);
        Assert.True(Assert.Single(db.PursuitCloseoutHistories).CleatusUpdated);
        Assert.True(Assert.Single(db.SalesAuditLogs).Success);
    }

    [Fact]
    public async Task CloseoutRetryAppendsHistoryWhenLocalRowExists()
    {
        var handler = new PathHandler();
        handler.OnGetColumns = () => ColumnsJson();
        handler.OnPatch = () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        var client = CleatClientTests.CreateClient(handler, apiKey: "unit-test-placeholder-key");
        await using var db = CreateDb();
        db.PursuitCloseouts.Add(new PursuitCloseout
        {
            PursuitId = "pur_retry",
            Outcome = "lost",
            ReasonCode = "capacity",
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-1),
            UpdatedAt = DateTimeOffset.UtcNow.AddDays(-1),
        });
        await db.SaveChangesAsync();
        var service = CreateService(client, db);

        var result = await service.CloseOutAsync(
            "pur_retry",
            new CloseoutRequest { Outcome = "lost", ReasonCode = "capacity" },
            new FeatureRequestActor("pat@etc.example", "oid-pat", "Pat"),
            CancellationToken.None);

        Assert.True(result.CleatusUpdated);
        Assert.Equal(1, await db.PursuitCloseouts.CountAsync());
        Assert.Equal(1, await db.PursuitCloseoutHistories.CountAsync());
        Assert.NotNull((await db.PursuitCloseouts.SingleAsync()).CleatusSyncedAt);
    }

    [Fact]
    public async Task LostWithoutReasonIsRejectedAndNotStored()
    {
        var handler = new CleatClientTests.QueueHandler();
        var client = CleatClientTests.CreateClient(handler, apiKey: "unit-test-placeholder-key");
        await using var db = CreateDb();
        var service = CreateService(client, db);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.CloseOutAsync(
                "pur_x",
                new CloseoutRequest { Outcome = "lost" },
                FeatureRequestActor.Anonymous,
                CancellationToken.None));

        Assert.Empty(db.PursuitCloseouts);
        Assert.Empty(db.SalesAuditLogs);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task DashboardHidesLocallyClosedFromNeedsCloseOut()
    {
        var handler = new PathHandler();
        handler.OnSearch = _ => SearchJson(id: "pur_open", contractId: "contract_1", phase: "submitted", due: "2020-01-01T00:00:00Z");
        var client = CleatClientTests.CreateClient(handler, apiKey: "unit-test-placeholder-key");
        await using var db = CreateDb();
        db.PursuitCloseouts.Add(new PursuitCloseout
        {
            PursuitId = "pur_open",
            Outcome = "lost",
            ReasonCode = "capacity",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
        var service = CreateService(client, db);

        var dashboard = await service.GetDashboardAsync(CancellationToken.None);

        var item = Assert.Single(dashboard.Items);
        Assert.False(item.NeedsCloseOut);
        Assert.Empty(dashboard.NeedsCloseOut);
        Assert.Single(dashboard.RetryCleatus);
        Assert.Null(item.Closeout!.CleatusSyncedAt);
    }

    [Fact]
    public async Task DashboardFillsMissingAgencyFromOpportunityOncePerContract()
    {
        var handler = new PathHandler();
        handler.OnSearch = status => status == "active"
            ? SearchTwoSameContract()
            : """{ "results": [], "has_more": false }""";
        handler.OnGetOpportunity = _ => """
            {
              "id": "contract_shared",
              "title": "Shared",
              "agency": "EPA",
              "deadline_date": "2027-01-01T00:00:00Z",
              "view_url": "https://www.cleat.ai/app/contracts/contract_shared"
            }
            """;
        var client = CleatClientTests.CreateClient(handler, apiKey: "unit-test-placeholder-key");
        await using var db = CreateDb();
        var service = CreateService(client, db);

        var dashboard = await service.GetDashboardAsync(CancellationToken.None);

        Assert.Equal(2, dashboard.Items.Count);
        Assert.All(dashboard.Items, item => Assert.Equal("EPA", item.Pursuit.Agency));
        Assert.Equal(1, handler.OpportunityCalls);
    }

    [Fact]
    public async Task DashboardMissingKeyDoesNotTouchDatabase()
    {
        var handler = new CleatClientTests.QueueHandler();
        var client = CleatClientTests.CreateClient(handler, apiKey: null);
        await using var db = CreateDb();
        db.PursuitCloseouts.Add(new PursuitCloseout
        {
            PursuitId = "pur_existing",
            Outcome = "won",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
        var service = CreateService(client, db);

        await Assert.ThrowsAsync<CleatNotConfiguredException>(
            () => service.GetDashboardAsync(CancellationToken.None));
        Assert.Empty(handler.Requests);
        Assert.Equal(1, await db.PursuitCloseouts.CountAsync());
    }

    [Fact]
    public async Task AuditListReturnsNewestFirst()
    {
        await using var db = CreateDb();
        var audit = new SalesAuditService(db);
        var actor = new FeatureRequestActor("pat@etc.example", "oid-pat", "Pat");
        await audit.RecordAsync(actor, "pursuit.closeout", "pursuit", "pur_1", "first", false, CancellationToken.None);
        await audit.RecordAsync(actor, "pursuit.closeout", "pursuit", "pur_2", "second", true, CancellationToken.None);

        var items = await audit.ListAsync(10, CancellationToken.None);
        Assert.Equal(2, items.Count);
        Assert.Equal("pur_2", items[0].EntityId);
        Assert.True(items[0].Success);
        Assert.Equal("pur_1", items[1].EntityId);
    }

    private static PipelineService CreateService(CleatClient client, IntranetDbContext db) =>
        new(client, db, new SalesAuditService(db), NullLogger<PipelineService>.Instance);

    private static IntranetDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<IntranetDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new IntranetDbContext(options);
    }

    private static HttpResponseMessage ColumnsJson() =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """{ "columns": [ { "id": "col_won", "title": "Won", "position": 4 }, { "id": "col_lost", "title": "Lost", "position": 5 } ] }""",
                Encoding.UTF8,
                "application/json"),
        };

    private static string SearchJson(string id, string contractId, string? phase, string? due) =>
        $$"""
        {
          "results": [
            {
              "id": "{{id}}",
              "contract_id": "{{contractId}}",
              "title": "Open pursuit",
              "phase": {{(phase is null ? "null" : $"\"{phase}\"")}},
              "outcome": null,
              "tags": [],
              "due_date": {{(due is null ? "null" : $"\"{due}\"")}},
              "match_score": 80,
              "archived": false,
              "view_url": "https://www.cleat.ai/app/pipeline/{{id}}"
            }
          ],
          "has_more": false
        }
        """;

    private static string SearchTwoSameContract() =>
        """
        {
          "results": [
            {
              "id": "pur_a",
              "contract_id": "contract_shared",
              "title": "A",
              "phase": "triage",
              "outcome": null,
              "tags": [],
              "due_date": null,
              "match_score": 80,
              "archived": false,
              "view_url": "https://www.cleat.ai/app/pipeline/pur_a"
            },
            {
              "id": "pur_b",
              "contract_id": "contract_shared",
              "title": "B",
              "phase": "preparing",
              "outcome": null,
              "tags": [],
              "due_date": null,
              "match_score": 81,
              "archived": false,
              "view_url": "https://www.cleat.ai/app/pipeline/pur_b"
            }
          ],
          "has_more": false
        }
        """;

    private sealed class PathHandler : HttpMessageHandler
    {
        public Func<string?, string> OnSearch { get; set; } = _ => """{ "results": [], "has_more": false }""";
        public Func<HttpResponseMessage> OnGetColumns { get; set; } = () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{ "columns": [] }""", Encoding.UTF8, "application/json"),
        };
        public Func<string, string> OnGetOpportunity { get; set; } = _ => """{ "id": "contract_x" }""";
        public Func<HttpResponseMessage> OnPatch { get; set; } = () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };

        public string Paths { get; private set; } = "";
        public string? LastPatchBody { get; private set; }
        public int OpportunityCalls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Paths += path + "\n";
            if (request.Method == HttpMethod.Patch)
            {
                LastPatchBody = request.Content is null
                    ? null
                    : await request.Content.ReadAsStringAsync(cancellationToken);
                return OnPatch();
            }

            if (path.Contains("/v1/pipeline/columns", StringComparison.Ordinal))
            {
                return OnGetColumns();
            }

            if (path.Contains("/v1/pipeline/search", StringComparison.Ordinal))
            {
                var query = request.RequestUri.Query;
                string? status = null;
                var idx = query.IndexOf("status=", StringComparison.Ordinal);
                if (idx >= 0)
                {
                    status = query[(idx + 7)..].Split('&')[0];
                }

                return Json(OnSearch(status));
            }

            if (path.Contains("/v1/opportunities/", StringComparison.Ordinal))
            {
                OpportunityCalls++;
                var id = path.Split('/')[^1];
                return Json(OnGetOpportunity(id));
            }

            return Json("{}");
        }

        private static HttpResponseMessage Json(string json) =>
            new(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
    }
}
