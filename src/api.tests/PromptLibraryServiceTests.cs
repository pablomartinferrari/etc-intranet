using System.Net;
using System.Security.Claims;
using Intranet.Api.Cleat;
using Intranet.Api.Data;
using Intranet.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace Intranet.Api.Tests;

public class PromptLibraryServiceTests
{
    [Fact]
    public async Task ListReconcilesMissingCleatusItemsAndBlankMeta()
    {
        var handler = new CleatClientTests.QueueHandler();
        handler.EnqueueJson("""
            {
              "categories": [ { "id": "cat_1", "name": "Capture" } ],
              "results": [ { "id": "skill_live", "title": "Live skill", "prompt_text": "hello", "is_owned_by_me": true } ]
            }
            """);
        await using var db = CreateDb();
        db.SalesPromptMetas.Add(new SalesPromptMeta
        {
            CleatusId = "skill_gone",
            Type = SalesPromptTypes.Skill,
            Description = "Deleted upstream",
            CreatedByUserId = "oid-pat",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
        var service = CreateService(handler, db, enforce: false);

        var list = await service.ListSkillsAsync(User("oid-pat"), CancellationToken.None);

        Assert.Equal(2, list.Items.Count);
        var live = Assert.Single(list.Items, item => item.Id == "skill_live");
        Assert.False(live.MissingFromCleatus);
        Assert.Equal("Live skill", live.Title);
        Assert.Empty(live.Meta.Tags);
        Assert.Null(live.Meta.Description);
        var missing = Assert.Single(list.Items, item => item.Id == "skill_gone");
        Assert.True(missing.MissingFromCleatus);
        Assert.Equal("Deleted upstream", missing.Title);
        Assert.True(list.CanCreate);
    }

    [Fact]
    public async Task CreateSavedSearchDisablesAlertsAndStoresLocalMinScore()
    {
        var handler = new CleatClientTests.QueueHandler();
        handler.EnqueueJson("""
            { "saved_search": { "id": "ss_1", "name": "Army", "filters": { "query": "lab" }, "notifications_enabled": false } }
            """);
        await using var db = CreateDb();
        var service = CreateService(handler, db, enforce: false);

        var created = await service.CreateSavedSearchAsync(
            new SavedSearchWriteRequest
            {
                Name = "Army",
                Filters = new SavedSearchFiltersDto { Query = "lab" },
                EmailAlerts = false,
                Description = "Lab work",
                Tags = ["army", "lab"],
                MinScore = 80,
            },
            User("oid-pat"),
            CancellationToken.None);

        Assert.Equal("ss_1", created.Id);
        Assert.False(created.NotificationsEnabled);
        Assert.Equal(80, created.Meta.MinScore);
        Assert.Equal(["army", "lab"], created.Meta.Tags);
        var body = Assert.Single(handler.Bodies);
        Assert.Contains("\"notifications_enabled\":false", body, StringComparison.Ordinal);
        var audit = Assert.Single(await db.SalesAuditLogs.ToListAsync());
        Assert.Equal("saved_search.create", audit.Action);
        Assert.True(audit.Success);
        Assert.Contains("alerts=False", audit.PayloadSummary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunSavedSearchAppliesLocalMinScoreAndRecordsStats()
    {
        var handler = new CleatClientTests.QueueHandler();
        handler.EnqueueJson("""
            { "results": [ { "id": "ss_1", "name": "Army", "filters": { "query": "lab", "notice_types": "solicitation" } } ] }
            """);
        handler.EnqueueJson("""
            {
              "results": [
                { "id": "contract_1", "title": "A", "match_score": 90, "in_pipeline": true },
                { "id": "contract_2", "title": "B", "match_score": 70, "in_pipeline": false }
              ]
            }
            """);
        await using var db = CreateDb();
        db.SalesPromptMetas.Add(new SalesPromptMeta
        {
            CleatusId = "ss_1",
            Type = SalesPromptTypes.SavedSearch,
            MinScore = 75,
            CreatedByUserId = "oid-pat",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
        var service = CreateService(handler, db, enforce: false);

        var result = await service.RunSavedSearchAsync("ss_1", cursor: null, User("oid-pat"), CancellationToken.None);

        Assert.Equal(2, result.Items.Count);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains("min_score=75", handler.Requests[1].RequestUri!.Query, StringComparison.Ordinal);
        var searchUri = handler.Requests[1].RequestUri!;
        Assert.Contains("notice_type=solicitation", searchUri.Query, StringComparison.Ordinal);
        var meta = Assert.Single(await db.SalesPromptMetas.ToListAsync());
        Assert.Equal(1, meta.RunCount);
        Assert.Equal(2, meta.LastResultCount);
        Assert.Equal(80, meta.LastAvgScore);
        Assert.Equal(1, meta.LastInPipelineCount);
        Assert.NotNull(meta.LastRunAt);
    }

    [Fact]
    public async Task CreateSkillAuditsFailureWhenCleatusIsDown()
    {
        var handler = new CleatClientTests.QueueHandler();
        handler.EnqueueStatus(HttpStatusCode.BadGateway);
        handler.EnqueueStatus(HttpStatusCode.BadGateway);
        handler.EnqueueStatus(HttpStatusCode.BadGateway);
        handler.EnqueueStatus(HttpStatusCode.BadGateway);
        await using var db = CreateDb();
        var service = CreateService(handler, db, enforce: false);

        await Assert.ThrowsAsync<CleatUpstreamException>(() =>
            service.CreateSkillAsync(
                new SkillWriteRequest { Title = "Broken", PromptText = "text" },
                User("oid-pat"),
                CancellationToken.None));

        var audit = Assert.Single(await db.SalesAuditLogs.ToListAsync());
        Assert.Equal("skill.create", audit.Action);
        Assert.False(audit.Success);
        Assert.Equal(0, await db.SalesPromptMetas.CountAsync());
    }

    [Fact]
    public async Task EnforceOnReaderCannotCreateButOwnerCanEdit()
    {
        var handler = new CleatClientTests.QueueHandler();
        handler.EnqueueJson("""{ "results": [ { "id": "skill_1", "title": "Mine", "prompt_text": "hello", "is_owned_by_me": false } ] }""");
        handler.EnqueueJson("""{ "skill": { "id": "skill_1", "title": "Mine edited", "prompt_text": "hello", "is_owned_by_me": false } }""");
        await using var db = CreateDb();
        db.SalesPromptMetas.Add(new SalesPromptMeta
        {
            CleatusId = "skill_1",
            Type = SalesPromptTypes.Skill,
            CreatedByUserId = "oid-pat",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
        var service = CreateService(handler, db, enforce: true);
        var owner = User("oid-pat", SalesRoles.Read);
        var stranger = User("oid-other", SalesRoles.Read);

        await Assert.ThrowsAsync<PromptLibraryForbiddenException>(() =>
            service.CreateSkillAsync(
                new SkillWriteRequest { Title = "Nope", PromptText = "x" },
                owner,
                CancellationToken.None));

        await Assert.ThrowsAsync<PromptLibraryForbiddenException>(() =>
            service.UpdateSkillAsync(
                "skill_1",
                new SkillWriteRequest { Title = "Hijack" },
                stranger,
                CancellationToken.None));

        var updated = await service.UpdateSkillAsync(
            "skill_1",
            new SkillWriteRequest { Title = "Mine edited" },
            owner,
            CancellationToken.None);
        Assert.Equal("Mine edited", updated.Title);
        Assert.Contains(db.SalesAuditLogs, row => row.Action == "skill.update" && row.Success);
    }

    [Fact]
    public async Task DuplicateSavedSearchCopiesFiltersAndDisablesAlerts()
    {
        var handler = new CleatClientTests.QueueHandler();
        handler.EnqueueJson("""
            { "results": [ { "id": "ss_src", "name": "Source", "filters": { "query": "lab" }, "notifications_enabled": true } ] }
            """);
        handler.EnqueueJson("""
            { "saved_search": { "id": "ss_copy", "name": "Copy of Source", "filters": { "query": "lab" }, "notifications_enabled": false } }
            """);
        await using var db = CreateDb();
        db.SalesPromptMetas.Add(new SalesPromptMeta
        {
            CleatusId = "ss_src",
            Type = SalesPromptTypes.SavedSearch,
            Tags = "army",
            Description = "note",
            MinScore = 70,
            CreatedByUserId = "oid-pat",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
        var service = CreateService(handler, db, enforce: false);

        var copy = await service.DuplicateSavedSearchAsync("ss_src", User("oid-pat"), CancellationToken.None);

        Assert.Equal("ss_copy", copy.Id);
        Assert.False(copy.NotificationsEnabled);
        Assert.Equal(70, copy.Meta.MinScore);
        Assert.Equal(["army"], copy.Meta.Tags);
        var createBody = handler.Bodies[1];
        Assert.Contains("\"notifications_enabled\":false", createBody, StringComparison.Ordinal);
        Assert.Contains("Copy of Source", createBody, StringComparison.Ordinal);
    }

    [Fact]
    public void ParseTagsNormalizesAndCaps()
    {
        var tags = PromptLibraryService.ParseTags(" Army, army, LAB , ");
        Assert.Equal(["army", "lab"], tags);
        Assert.Equal("army,lab", PromptLibraryService.SerializeTags(tags));
    }

    private static PromptLibraryService CreateService(
        CleatClientTests.QueueHandler handler,
        IntranetDbContext db,
        bool enforce)
    {
        var client = CleatClientTests.CreateClient(handler, apiKey: "unit-test-placeholder-key");
        return new PromptLibraryService(
            client,
            db,
            new SalesAuditService(db),
            Options.Create(new SalesOptions { EnforceRoles = enforce }));
    }

    private static IntranetDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<IntranetDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new IntranetDbContext(options);
    }

    private static ClaimsPrincipal User(string oid, params string[] roles)
    {
        var claims = new List<Claim>
        {
            new("oid", oid),
            new(ClaimTypes.Name, "Pat"),
            new(ClaimTypes.Email, "pat@etc.example"),
        };
        claims.AddRange(roles.Select(role => new Claim(ClaimTypes.Role, role)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType: "test"));
    }
}
