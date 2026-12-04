using Intranet.Api.Agentic;
using Intranet.Api.Agentic.Data;
using Intranet.Api.Agentic.Repository;
using Intranet.Api.Data;
using Intranet.Api.KnowledgeBase.Options;
using Intranet.Api.KnowledgeBase.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Intranet.Api.Tests;

public class WorkspaceGeneralProjectTests
{
    [Fact]
    public async Task CreateChatWithoutProjectReturns400()
    {
        await using var harness = await Harness.CreateAsync();
        var ex = await Assert.ThrowsAsync<AgenticException>(() =>
            harness.Service.CreateChatAsync(
                harness.Actor,
                new CreateChatRequestDto("Loose", null, null, false),
                CancellationToken.None));
        Assert.Equal(400, ex.StatusCode);
        Assert.Contains("project is required", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(harness.Db.AgenticChats);
    }

    [Fact]
    public async Task CreateChatWithEmptyProjectIdReturns400()
    {
        await using var harness = await Harness.CreateAsync();
        var ex = await Assert.ThrowsAsync<AgenticException>(() =>
            harness.Service.CreateChatAsync(
                harness.Actor,
                new CreateChatRequestDto("Loose", Guid.Empty, null, false),
                CancellationToken.None));
        Assert.Equal(400, ex.StatusCode);
    }

    [Fact]
    public async Task CreateChatWithProjectPersistsScope()
    {
        await using var harness = await Harness.CreateAsync();
        var project = await harness.Service.CreateProjectAsync(
            harness.Actor,
            new CreateProjectRequestDto("Alpha", null),
            CancellationToken.None);
        var chat = await harness.Service.CreateChatAsync(
            harness.Actor,
            new CreateChatRequestDto("Scoped", project.Id, null, false),
            CancellationToken.None);
        Assert.Equal(project.Id, chat.ProjectId);
        Assert.Equal("Scoped", chat.Title);
    }

    [Fact]
    public async Task FolderChatAttachesToGeneralWhenProjectOmitted()
    {
        await using var harness = await Harness.CreateAsync();
        var folder = await harness.Service.CreateFolderAsync(harness.Actor, harness.RootId, "Bids", CancellationToken.None);
        var chat = await harness.Service.CreateChatAsync(
            harness.Actor,
            new CreateChatRequestDto("Folder topic", null, folder.Id, false),
            CancellationToken.None);

        Assert.Equal(folder.Id, chat.FolderId);
        Assert.NotNull(chat.ProjectId);
        var project = await harness.Db.AgenticProjects.AsNoTracking().SingleAsync(p => p.Id == chat.ProjectId);
        Assert.Equal(GeneralProject.Name, project.Name);
        Assert.Equal(harness.Actor.Oid, project.OwnerOid);
    }

    [Fact]
    public async Task DocumentChatAttachesToGeneralWhenProjectOmitted()
    {
        await using var harness = await Harness.CreateAsync();
        await using var stream = new MemoryStream("notes"u8.ToArray());
        var doc = await harness.Service.UploadAsync(
            harness.Actor,
            harness.RootId,
            "notes.txt",
            "text/plain",
            stream,
            CancellationToken.None);
        var chat = await harness.Service.CreateChatAsync(
            harness.Actor,
            new CreateChatRequestDto("About notes", null, null, false, doc.Id),
            CancellationToken.None);

        Assert.Equal(doc.Id, chat.DocumentId);
        Assert.Equal(doc.FolderId, chat.FolderId);
        var project = await harness.Db.AgenticProjects.AsNoTracking().SingleAsync(p => p.Id == chat.ProjectId);
        Assert.Equal(GeneralProject.Name, project.Name);
    }

    [Fact]
    public async Task SidebarCreatesGeneralForNewUsersAndLeavesMyChatsEmpty()
    {
        await using var harness = await Harness.CreateAsync();
        Assert.Empty(harness.Db.AgenticProjects);

        var sidebar = await harness.Service.GetSidebarAsync(harness.Actor, CancellationToken.None);

        Assert.Contains(sidebar.Projects, p => p.Name == GeneralProject.Name);
        Assert.Empty(sidebar.MyChats);
        Assert.True(await harness.Db.AgenticProjects.AnyAsync(p =>
            p.OwnerOid == harness.Actor.Oid && p.Name == GeneralProject.Name));
    }

    [Fact]
    public async Task AssignOrphanChatsMovesEachOwnerIntoTheirGeneralProject()
    {
        await using var harness = await Harness.CreateAsync();
        var now = DateTimeOffset.UtcNow;
        var ownerA = "owner-a";
        var ownerB = "owner-b";
        harness.Db.AgenticChats.AddRange(
            new AgenticChat
            {
                Id = Guid.NewGuid(),
                OwnerOid = ownerA,
                Title = "A orphan",
                CreatedAt = now,
                UpdatedAt = now,
            },
            new AgenticChat
            {
                Id = Guid.NewGuid(),
                OwnerOid = ownerA,
                Title = "A other",
                CreatedAt = now,
                UpdatedAt = now,
            },
            new AgenticChat
            {
                Id = Guid.NewGuid(),
                OwnerOid = ownerB,
                Title = "B orphan",
                CreatedAt = now,
                UpdatedAt = now,
            });
        await harness.Db.SaveChangesAsync();

        var moved = await GeneralProject.AssignOrphanChatsAsync(harness.Db, ownerOid: null, CancellationToken.None);

        Assert.Equal(3, moved);
        Assert.Equal(2, await harness.Db.AgenticProjects.CountAsync(p => p.Name == GeneralProject.Name));
        var generalA = await harness.Db.AgenticProjects.SingleAsync(p => p.OwnerOid == ownerA && p.Name == GeneralProject.Name);
        var generalB = await harness.Db.AgenticProjects.SingleAsync(p => p.OwnerOid == ownerB && p.Name == GeneralProject.Name);
        Assert.All(
            await harness.Db.AgenticChats.Where(c => c.OwnerOid == ownerA).ToListAsync(),
            c => Assert.Equal(generalA.Id, c.ProjectId));
        Assert.All(
            await harness.Db.AgenticChats.Where(c => c.OwnerOid == ownerB).ToListAsync(),
            c => Assert.Equal(generalB.Id, c.ProjectId));
        Assert.Equal(0, await GeneralProject.AssignOrphanChatsAsync(harness.Db, ownerOid: null, CancellationToken.None));
    }

    [Fact]
    public async Task GetSidebarReparentsOrphansForTheActor()
    {
        await using var harness = await Harness.CreateAsync();
        var now = DateTimeOffset.UtcNow;
        var orphan = new AgenticChat
        {
            Id = Guid.NewGuid(),
            OwnerOid = harness.Actor.Oid,
            Title = "Stray",
            CreatedAt = now,
            UpdatedAt = now,
        };
        harness.Db.AgenticChats.Add(orphan);
        await harness.Db.SaveChangesAsync();

        var sidebar = await harness.Service.GetSidebarAsync(harness.Actor, CancellationToken.None);
        var general = Assert.Single(sidebar.Projects, p => p.Name == GeneralProject.Name);
        Assert.Empty(sidebar.MyChats);
        Assert.Contains(sidebar.ScopedChats, c => c.Id == orphan.Id && c.ProjectId == general.Id);
        Assert.Equal(general.Id, (await harness.Db.AgenticChats.SingleAsync(c => c.Id == orphan.Id)).ProjectId);
    }

    [Fact]
    public async Task SharedRecipientSeesTopicWithoutOwningItsProject()
    {
        await using var harness = await Harness.CreateAsync();
        var project = await harness.Service.CreateProjectAsync(
            harness.Actor,
            new CreateProjectRequestDto("Owner only", null),
            CancellationToken.None);
        var chat = await harness.Service.CreateChatAsync(
            harness.Actor,
            new CreateChatRequestDto("Shared topic", project.Id, null, false),
            CancellationToken.None);
        await harness.Service.AddShareAsync(
            harness.Actor,
            chat.Id,
            new CreateShareRequestDto("user", "recipient-oid", "viewer", "Recipient", "recipient@etc.local"),
            CancellationToken.None);

        var recipient = new WorkspaceActor("recipient-oid", "Recipient", "recipient@etc.local");
        var theirSidebar = await harness.Service.GetSidebarAsync(recipient, CancellationToken.None);
        Assert.Contains(theirSidebar.SharedWithMe, c => c.Id == chat.Id && c.ProjectName == "Owner only");
        Assert.DoesNotContain(theirSidebar.Projects, p => p.Id == project.Id);
        Assert.Contains(theirSidebar.Projects, p => p.Name == GeneralProject.Name);

        var viewed = await harness.Service.GetChatAsync(recipient, chat.Id, CancellationToken.None);
        Assert.Equal(chat.Id, viewed.Id);
        Assert.Equal("viewer", viewed.Role);
    }

    [Fact]
    public async Task UpdateCannotClearProjectId()
    {
        await using var harness = await Harness.CreateAsync();
        var project = await harness.Service.CreateProjectAsync(
            harness.Actor,
            new CreateProjectRequestDto("Alpha", null),
            CancellationToken.None);
        var chat = await harness.Service.CreateChatAsync(
            harness.Actor,
            new CreateChatRequestDto("Keep me", project.Id, null, false),
            CancellationToken.None);

        var ex = await Assert.ThrowsAsync<AgenticException>(() =>
            harness.Service.UpdateChatAsync(
                harness.Actor,
                chat.Id,
                new UpdateChatRequestDto(null, Guid.Empty, null, null),
                CancellationToken.None));
        Assert.Equal(400, ex.StatusCode);
        Assert.Equal(project.Id, (await harness.Db.AgenticChats.SingleAsync(c => c.Id == chat.Id)).ProjectId);
    }

    [Fact]
    public void MigrationSqlCreatesGeneralAndReparentsOrphans()
    {
        var path = FindMigration("AssignOrphanChatsToGeneral");
        var sql = File.ReadAllText(path);
        Assert.Contains("AgenticProjects", sql, StringComparison.Ordinal);
        Assert.Contains("AgenticChats", sql, StringComparison.Ordinal);
        Assert.Contains("General", sql, StringComparison.Ordinal);
        Assert.Contains("ProjectId", sql, StringComparison.Ordinal);
        Assert.Contains("OwnerOid", sql, StringComparison.Ordinal);
    }

    private static string FindMigration(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "api", "Migrations");
            if (Directory.Exists(candidate))
            {
                var match = Directory.GetFiles(candidate, $"*{name}.cs")
                    .FirstOrDefault(p => !p.EndsWith(".Designer.cs", StringComparison.Ordinal));
                if (match is not null)
                {
                    return match;
                }
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException($"Could not find migration {name}.");
    }

    private sealed class Harness : IAsyncDisposable
    {
        public required IntranetDbContext Db { get; init; }
        public required WorkspaceService Service { get; init; }
        public required Guid RootId { get; init; }
        public required string RootPath { get; init; }
        public WorkspaceActor Actor { get; } = new("tester", "Tester", "tester@etc.local");

        public static async Task<Harness> CreateAsync()
        {
            var db = new IntranetDbContext(new DbContextOptionsBuilder<IntranetDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);
            var rootPath = Path.Combine(Path.GetTempPath(), "ws-general-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(rootPath);
            var root = new AgenticRepoFolder
            {
                Id = Guid.NewGuid(),
                Name = "Root",
                Path = "Root",
                IsPublic = true,
                IsIndexed = true,
                CreatedAt = DateTimeOffset.UtcNow,
            };
            db.AgenticRepoFolders.Add(root);
            await db.SaveChangesAsync();
            var hosted = new ScriptedChatClient();
            var search = new LocalRepositorySearch(db);
            var options = Options.Create(new AgenticOptions { Enabled = true, RepositoryRoot = rootPath });
            var env = new StubWebEnvironment { ContentRootPath = rootPath };
            var router = new ChatCompletionRouter(
                new ScriptedChatClient(),
                hosted,
                new ScriptedHealthProbe(),
                new KnowledgeBaseFallbackOptions { ApiKey = "unit-test-placeholder-key" },
                NullLogger<ChatCompletionRouter>.Instance);
            var service = new WorkspaceService(
                db,
                new FakeDirectory(),
                search,
                new RepositoryReindexService(db, search, options, env, NullLogger<RepositoryReindexService>.Instance),
                new WorkspaceChatComposer(router, search, NullLogger<WorkspaceChatComposer>.Instance),
                router,
                options,
                env);
            return new Harness { Db = db, Service = service, RootId = root.Id, RootPath = rootPath };
        }

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            try
            {
                if (Directory.Exists(RootPath))
                {
                    Directory.Delete(RootPath, recursive: true);
                }
            }
            catch (IOException)
            {
            }
        }
    }

    private sealed class FakeDirectory : IWorkspaceDirectory
    {
        public IReadOnlyList<DirectoryPrincipalDto> LocalPrincipals => [];
        public bool GraphConfigured => false;

        public Task<IReadOnlyList<DirectoryPrincipalDto>> SearchAsync(string query, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DirectoryPrincipalDto>>([]);

        public Task<IReadOnlySet<string>> CheckMemberGroupsAsync(
            string userOid,
            IReadOnlyCollection<string> groupOids,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<string>>(new HashSet<string>(StringComparer.OrdinalIgnoreCase));
    }

    private sealed class StubWebEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "tests";
        public string WebRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class ScriptedChatClient : IChatCompletionClient
    {
        public string ProviderName => "openai";
        public string ModelName => "gpt-4o-mini";

        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken) =>
            Task.FromResult("ok");
    }

    private sealed class ScriptedHealthProbe : IOllamaHealthProbe
    {
        public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
        public void Invalidate() { }
    }
}
