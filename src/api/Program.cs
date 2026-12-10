using Intranet.Api.Agentic;
using Intranet.Api.Cleat;
using Intranet.Api.Data;
using Intranet.Api.Data.Entities;
using Intranet.Api.FeatureRequests;
using Intranet.Api.Help;
using Intranet.Api.KnowledgeBase;
using Intranet.Api.KnowledgeBase.Services;
using Intranet.Api.MultifamilyLbp;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Web;
using Microsoft.OpenApi;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<IntranetDbContext>(options =>
{
    var connectionString = builder.Configuration.GetConnectionString("IntranetDb")
        ?? throw new InvalidOperationException("Connection string 'IntranetDb' is not configured.");
    options.UseNpgsql(connectionString);
});

builder.Services.AddHealthChecks()
    .AddDbContextCheck<IntranetDbContext>();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddMicrosoftIdentityWebApi(builder.Configuration.GetSection("AzureAd"))
    .EnableTokenAcquisitionToCallDownstreamApi()
    .AddInMemoryTokenCaches();
builder.Services.Configure<SalesOptions>(builder.Configuration.GetSection(SalesOptions.SectionName));
builder.Services.AddSingleton<IAuthorizationHandler, SalesAccessHandler>();
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(SalesRoles.PolicyRead, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.AddRequirements(new SalesAccessRequirement(write: false));
    });
    options.AddPolicy(SalesRoles.PolicyWrite, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.AddRequirements(new SalesAccessRequirement(write: true));
    });
});
builder.Services.AddMemoryCache();
builder.Services.Configure<CleatOptions>(builder.Configuration.GetSection(CleatOptions.SectionName));
builder.Services.AddHttpClient<CleatClient>((sp, client) =>
{
    var options = sp.GetRequiredService<IOptions<CleatOptions>>().Value;
    var origin = options.ResolvedBaseUrl.TrimEnd('/');
    client.BaseAddress = new Uri(origin + "/");
    client.Timeout = TimeSpan.FromSeconds(30);
});
builder.Services.AddScoped<SalesAuditService>();
builder.Services.AddScoped<PipelineService>();
builder.Services.AddScoped<PromptLibraryService>();
builder.Services.AddScoped<TestBenchService>();
builder.Services.AddScoped<IFeatureRequestLlm, OllamaFeatureRequestLlm>();
builder.Services.Configure<FeatureRequestOptions>(
    builder.Configuration.GetSection(FeatureRequestOptions.SectionName));
builder.Services.Configure<FeatureRequestSmsOptions>(
    builder.Configuration.GetSection(FeatureRequestSmsOptions.SectionName));
builder.Services.Configure<FeatureRequestEmailOptions>(
    builder.Configuration.GetSection(FeatureRequestEmailOptions.SectionName));
builder.Services.AddHttpClient<IFeatureRequestSmsClient, TwilioFeatureRequestSmsClient>((_, client) =>
{
    client.BaseAddress = new Uri("https://api.twilio.com/");
    client.Timeout = TimeSpan.FromSeconds(15);
});
builder.Services.AddScoped<GraphFeatureRequestEmailClient>();
builder.Services.AddScoped<SmtpFeatureRequestEmailClient>();
builder.Services.AddScoped<IFeatureRequestEmailClient, FeatureRequestEmailClient>();
builder.Services.AddScoped<FeatureRequestService>();
builder.Services.AddMultifamilyLbp(builder.Configuration);
builder.Services.AddKnowledgeBase(builder.Configuration);
builder.Services.AddHelpAgent();
builder.Services.AddAgenticWorkspace(builder.Configuration);

var enableSwagger = builder.Environment.IsDevelopment()
    || builder.Configuration.GetValue("Swagger:Enabled", false);
if (enableSwagger)
{
    builder.Services.AddSwaggerGen(options =>
    {
        options.SwaggerDoc("v1", new OpenApiInfo
        {
            Title = "ETC Intranet API",
            Version = "v1",
            Description = "Intranet endpoints, CLEATUS opportunities/pipeline, and multifamily lead inspection.",
        });
        options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
        {
            Name = "Authorization",
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            In = ParameterLocation.Header,
            Description = "Microsoft Entra access token with the API scope (same token the React app sends).",
        });
        options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference("Bearer", document)] = [],
        });
    });
}
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("DevCors", policy =>
    {
        policy.WithOrigins("http://localhost:5173")
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

var app = builder.Build();

var startupLogger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
if (app.Environment.IsDevelopment())
{
    startupLogger.LogInformation(
        "Environment={Environment} AzureAd:TenantId={TenantId} AzureAd:Audience={Audience}",
        app.Environment.EnvironmentName,
        builder.Configuration["AzureAd:TenantId"],
        builder.Configuration["AzureAd:Audience"]);
}

try
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<IntranetDbContext>();
    await db.Database.MigrateAsync();
    try
    {
        await app.MigrateMultifamilyDatabaseAsync();
    }
    catch (Exception mfEx)
    {
        startupLogger.LogWarning(mfEx, "Multifamily database init skipped.");
    }
    try
    {
        await app.InitializeKnowledgeDatabaseAsync();
    }
    catch (Exception kbEx)
    {
        startupLogger.LogWarning(kbEx, "Knowledge database init skipped; Chat at /knowledge needs KnowledgeDb. Agentic workspace still initializes.");
    }
    await app.InitializeAgenticWorkspaceAsync();

    if (!await db.SiteMessages.AnyAsync())
    {
        db.SiteMessages.Add(new()
        {
            Title = "Welcome to ETC intranet",
            Body = "Your ETC React + .NET API + PostgreSQL starter is running.",
            CreatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }
}
catch (Exception ex)
{
    // Do not block Kestrel from starting — Azure health checks and logs need the process up.
    startupLogger.LogError(ex, "Database migration/seed failed at startup. Fix ConnectionStrings:IntranetDb in App Service settings.");
}

var sharePointSiteUrl = builder.Configuration["SharePoint:SiteUrl"];
var graphClientSecret = builder.Configuration["AzureAd:ClientSecret"];
if (string.IsNullOrWhiteSpace(sharePointSiteUrl) || string.IsNullOrWhiteSpace(graphClientSecret))
{
    startupLogger.LogWarning(
        "SharePoint import is disabled. Set SharePoint:SiteUrl and AzureAd:ClientSecret (plus Graph Sites.Read.All application permission) to enable import-legacy.");
}

if (enableSwagger)
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "ETC Intranet API v1");
        options.DocumentTitle = "ETC Intranet API";
        options.RoutePrefix = "swagger";
    });
}

if (app.Environment.IsDevelopment())
{
    app.UseCors("DevCors");
}
else
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
}

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAgenticDevIdentity();
app.UseAuthorization();

// Liveness: no DB — used by Azure App Service health check (see app-service.bicep).
app.MapGet("/health/live", () => Results.Ok(new { status = "alive", timestamp = DateTimeOffset.UtcNow }));

app.MapHealthChecks("/health");

app.MapGet("/api/status", async (IntranetDbContext db, CancellationToken cancellationToken) =>
{
    var canConnect = await db.Database.CanConnectAsync(cancellationToken);
    var messageCount = canConnect ? await db.SiteMessages.CountAsync(cancellationToken) : 0;

    return Results.Ok(new
    {
        service = "intranet-api",
        database = canConnect ? "connected" : "unavailable",
        messageCount,
        timestamp = DateTimeOffset.UtcNow,
    });
}).RequireAuthorization();

app.MapGet("/api/messages", async (IntranetDbContext db, CancellationToken cancellationToken) =>
{
    var messages = await db.SiteMessages
        .OrderByDescending(m => m.CreatedAt)
        .Take(10)
        .Select(m => new { m.Id, m.Title, m.Body, m.CreatedAt })
        .ToListAsync(cancellationToken);

    return Results.Ok(messages);
}).RequireAuthorization();

app.MapControllers().RequireAuthorization();
app.MapAgenticWorkspace();

app.MapGet("/api/cleat/recommendations", async (
    CleatClient cleat,
    CancellationToken cancellationToken,
    double? minScore,
    int? limit,
    string? cursor) =>
{
    try
    {
        var score = minScore is null ? 80 : Math.Clamp(minScore.Value, 0, 100);
        var pageSize = limit is null ? 20 : Math.Clamp(limit.Value, 1, 100);
        var result = await cleat.GetRecommendationsAsync(score, pageSize, cursor, cancellationToken);
        return Results.Ok(result);
    }
    catch (Exception ex) when (ex is CleatNotConfiguredException or CleatUpstreamException)
    {
        return MapCleatError(ex);
    }
}).RequireAuthorization(SalesRoles.PolicyRead);

app.MapGet("/api/cleat/opportunities/{id}", async (
    string id,
    CleatClient cleat,
    CancellationToken cancellationToken) =>
{
    if (!CleatClient.IsValidOpportunityId(id))
    {
        return Results.Json(
            new CleatErrorResponse
            {
                Error = "invalid_opportunity_id",
                Message = "Opportunity id looks invalid.",
            },
            statusCode: StatusCodes.Status400BadRequest);
    }

    try
    {
        var opportunity = await cleat.GetOpportunityAsync(id, cancellationToken);
        return opportunity is null
            ? Results.Json(
                new CleatErrorResponse
                {
                    Error = "cleat_not_found",
                    Message = "Opportunity not found in CLEATUS.",
                },
                statusCode: StatusCodes.Status404NotFound)
            : Results.Ok(opportunity);
    }
    catch (Exception ex) when (ex is CleatNotConfiguredException or CleatUpstreamException)
    {
        return MapCleatError(ex);
    }
}).RequireAuthorization(SalesRoles.PolicyRead);

app.MapGet("/api/cleat/status", async (
    CleatClient cleat,
    CancellationToken cancellationToken) =>
{
    try
    {
        var status = await cleat.GetKeyStatusAsync(cancellationToken);
        return Results.Ok(status);
    }
    catch (Exception ex) when (ex is CleatNotConfiguredException or CleatUpstreamException)
    {
        return MapCleatError(ex);
    }
}).RequireAuthorization(SalesRoles.PolicyRead);

app.MapGet("/api/cleat/audit", async (
    SalesAuditService audit,
    CancellationToken cancellationToken,
    int? limit) =>
{
    var items = await audit.ListAsync(limit ?? 50, cancellationToken);
    return Results.Ok(new { items });
}).RequireAuthorization(SalesRoles.PolicyWrite);

app.MapGet("/api/cleat/pipeline", async (
    PipelineService pipeline,
    CancellationToken cancellationToken) =>
{
    try
    {
        var dashboard = await pipeline.GetDashboardAsync(cancellationToken);
        return Results.Ok(dashboard);
    }
    catch (Exception ex) when (ex is CleatNotConfiguredException or CleatUpstreamException)
    {
        return MapCleatError(ex);
    }
}).RequireAuthorization(SalesRoles.PolicyRead);

app.MapPost("/api/cleat/pursuits/{id}/close-out", async (
    string id,
    CloseoutRequest request,
    PipelineService pipeline,
    ClaimsPrincipal user,
    CancellationToken cancellationToken) =>
{
    if (!CleatClient.IsValidOpportunityId(id))
    {
        return Results.Json(
            new CleatErrorResponse
            {
                Error = "invalid_pursuit_id",
                Message = "Pursuit id looks invalid.",
            },
            statusCode: StatusCodes.Status400BadRequest);
    }

    try
    {
        var result = await pipeline.CloseOutAsync(
            id,
            request,
            FeatureRequestActor.FromUser(user),
            cancellationToken);
        if (result.CleatusUpdated)
        {
            return Results.Ok(result);
        }

        var status = result.Error == "cleat_api_key_missing"
            ? StatusCodes.Status503ServiceUnavailable
            : result.Error == "cleat_not_found"
                ? StatusCodes.Status404NotFound
                : StatusCodes.Status502BadGateway;
        return Results.Json(result, statusCode: status);
    }
    catch (ArgumentException ex)
    {
        return Results.Json(
            new CleatErrorResponse { Error = "invalid_closeout", Message = ex.Message },
            statusCode: StatusCodes.Status400BadRequest);
    }
    catch (Exception ex) when (ex is CleatNotConfiguredException or CleatUpstreamException)
    {
        return MapCleatError(ex);
    }
}).RequireAuthorization(SalesRoles.PolicyWrite);

app.MapGet("/api/cleat/skills", async (
    PromptLibraryService prompts,
    ClaimsPrincipal user,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await prompts.ListSkillsAsync(user, cancellationToken));
    }
    catch (Exception ex) when (ex is CleatNotConfiguredException or CleatUpstreamException)
    {
        return MapCleatError(ex);
    }
}).RequireAuthorization(SalesRoles.PolicyRead);

app.MapPost("/api/cleat/skills", async (
    SkillWriteRequest request,
    PromptLibraryService prompts,
    ClaimsPrincipal user,
    CancellationToken cancellationToken) =>
{
    return await MapPromptLibraryCall(() => prompts.CreateSkillAsync(request, user, cancellationToken));
}).RequireAuthorization(SalesRoles.PolicyRead);

app.MapPatch("/api/cleat/skills/{id}", async (
    string id,
    SkillWriteRequest request,
    PromptLibraryService prompts,
    ClaimsPrincipal user,
    CancellationToken cancellationToken) =>
{
    return await MapPromptLibraryCall(() => prompts.UpdateSkillAsync(id, request, user, cancellationToken));
}).RequireAuthorization(SalesRoles.PolicyRead);

app.MapDelete("/api/cleat/skills/{id}", async (
    string id,
    PromptLibraryService prompts,
    ClaimsPrincipal user,
    CancellationToken cancellationToken) =>
{
    return await MapPromptLibraryCall(async () =>
    {
        await prompts.DeleteSkillAsync(id, user, cancellationToken);
        return Results.NoContent();
    });
}).RequireAuthorization(SalesRoles.PolicyRead);

app.MapPost("/api/cleat/skills/{id}/duplicate", async (
    string id,
    PromptLibraryService prompts,
    ClaimsPrincipal user,
    CancellationToken cancellationToken) =>
{
    return await MapPromptLibraryCall(() => prompts.DuplicateSkillAsync(id, user, cancellationToken));
}).RequireAuthorization(SalesRoles.PolicyRead);

app.MapGet("/api/cleat/saved-searches", async (
    PromptLibraryService prompts,
    ClaimsPrincipal user,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await prompts.ListSavedSearchesAsync(user, cancellationToken));
    }
    catch (Exception ex) when (ex is CleatNotConfiguredException or CleatUpstreamException)
    {
        return MapCleatError(ex);
    }
}).RequireAuthorization(SalesRoles.PolicyRead);

app.MapPost("/api/cleat/saved-searches", async (
    SavedSearchWriteRequest request,
    PromptLibraryService prompts,
    ClaimsPrincipal user,
    CancellationToken cancellationToken) =>
{
    return await MapPromptLibraryCall(() => prompts.CreateSavedSearchAsync(request, user, cancellationToken));
}).RequireAuthorization(SalesRoles.PolicyRead);

app.MapPatch("/api/cleat/saved-searches/{id}", async (
    string id,
    SavedSearchWriteRequest request,
    PromptLibraryService prompts,
    ClaimsPrincipal user,
    CancellationToken cancellationToken) =>
{
    return await MapPromptLibraryCall(() => prompts.UpdateSavedSearchAsync(id, request, user, cancellationToken));
}).RequireAuthorization(SalesRoles.PolicyRead);

app.MapDelete("/api/cleat/saved-searches/{id}", async (
    string id,
    PromptLibraryService prompts,
    ClaimsPrincipal user,
    CancellationToken cancellationToken) =>
{
    return await MapPromptLibraryCall(async () =>
    {
        await prompts.DeleteSavedSearchAsync(id, user, cancellationToken);
        return Results.NoContent();
    });
}).RequireAuthorization(SalesRoles.PolicyRead);

app.MapPost("/api/cleat/saved-searches/{id}/duplicate", async (
    string id,
    PromptLibraryService prompts,
    ClaimsPrincipal user,
    CancellationToken cancellationToken) =>
{
    return await MapPromptLibraryCall(() => prompts.DuplicateSavedSearchAsync(id, user, cancellationToken));
}).RequireAuthorization(SalesRoles.PolicyRead);

app.MapGet("/api/cleat/saved-searches/{id}/run", async (
    string id,
    PromptLibraryService prompts,
    ClaimsPrincipal user,
    CancellationToken cancellationToken,
    string? cursor) =>
{
    return await MapPromptLibraryCall(() => prompts.RunSavedSearchAsync(id, cursor, user, cancellationToken));
}).RequireAuthorization(SalesRoles.PolicyRead);

app.MapGet("/api/cleat/test-bench", async (
    TestBenchService bench,
    ClaimsPrincipal user) =>
{
    return await MapTestBenchCall(() => Task.FromResult(bench.GetConfig(user)));
}).RequireAuthorization(SalesRoles.PolicyRead);

app.MapPost("/api/cleat/test-bench/propose", async (
    TestBenchProposeRequest request,
    TestBenchService bench,
    CancellationToken cancellationToken) =>
{
    return await MapTestBenchCall(() => bench.ProposeAsync(request, cancellationToken));
}).RequireAuthorization(SalesRoles.PolicyRead);

app.MapPost("/api/cleat/test-bench/run", async (
    TestBenchRunRequest request,
    TestBenchService bench,
    ClaimsPrincipal user,
    CancellationToken cancellationToken) =>
{
    return await MapTestBenchCall(() => bench.RunAsync(request, user, cancellationToken));
}).RequireAuthorization(SalesRoles.PolicyRead);

app.MapPost("/api/cleat/test-bench/save-search", async (
    SavedSearchWriteRequest request,
    TestBenchService bench,
    ClaimsPrincipal user,
    CancellationToken cancellationToken) =>
{
    return await MapTestBenchCall(() => bench.SaveAsSavedSearchAsync(request, user, cancellationToken));
}).RequireAuthorization(SalesRoles.PolicyRead);

app.MapGet("/api/cleat/test-bench/credits", async (
    TestBenchService bench,
    CancellationToken cancellationToken) =>
{
    return await MapTestBenchCall(() => bench.GetCreditsAsync(cancellationToken));
}).RequireAuthorization(SalesRoles.PolicyRead);

app.MapGet("/api/cleat/test-bench/workflows", async (
    TestBenchService bench,
    CancellationToken cancellationToken) =>
{
    return await MapTestBenchCall(() => bench.ListWorkflowsAsync(cancellationToken));
}).RequireAuthorization(SalesRoles.PolicyRead);

app.MapPost("/api/cleat/test-bench/workflows/{id}/run", async (
    string id,
    TestBenchWorkflowRunRequest request,
    TestBenchService bench,
    ClaimsPrincipal user,
    CancellationToken cancellationToken) =>
{
    return await MapTestBenchCall(() => bench.RunWorkflowAsync(id, request, user, cancellationToken));
}).RequireAuthorization(SalesRoles.PolicyRead);

app.MapGet("/api/cleat/test-bench/workflows/runs/{runId}", async (
    string runId,
    TestBenchService bench,
    CancellationToken cancellationToken) =>
{
    return await MapTestBenchCall(() => bench.GetWorkflowRunAsync(runId, cancellationToken));
}).RequireAuthorization(SalesRoles.PolicyRead);

app.MapPost("/api/feature-requests", async (
    CreateFeatureRequestBody body,
    FeatureRequestService features,
    ClaimsPrincipal user,
    CancellationToken cancellationToken) =>
{
    try
    {
        var created = await features.CreateAsync(
            body.Page ?? string.Empty,
            body.RawText ?? string.Empty,
            FeatureRequestActor.FromUser(user).CreatedBy,
            cancellationToken,
            body.AreaLabel);
        return Results.Ok(created);
    }
    catch (ArgumentException ex)
    {
        return Results.Json(
            new { error = "invalid_feature_request", message = ex.Message },
            statusCode: StatusCodes.Status400BadRequest);
    }
}).RequireAuthorization();

app.MapGet("/api/feature-requests/meta", (
    FeatureRequestService features,
    ClaimsPrincipal user) =>
{
    return Results.Ok(features.GetMeta(FeatureRequestActor.FromUser(user)));
}).RequireAuthorization();

app.MapGet("/api/feature-requests", async (
    FeatureRequestService features,
    ClaimsPrincipal user,
    CancellationToken cancellationToken) =>
{
    var items = await features.ListAsync(FeatureRequestActor.FromUser(user), cancellationToken);
    return Results.Ok(new { items });
}).RequireAuthorization();

app.MapPatch("/api/feature-requests/{id:int}", async (
    int id,
    UpdateFeatureRequestStatusBody body,
    FeatureRequestService features,
    ClaimsPrincipal user,
    CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await features.UpdateStatusAsync(
            id,
            body.Status ?? string.Empty,
            FeatureRequestActor.FromUser(user),
            cancellationToken);
        return updated is null
            ? Results.Json(
                new { error = "not_found", message = "Feature request not found." },
                statusCode: StatusCodes.Status404NotFound)
            : Results.Ok(updated);
    }
    catch (FeatureRequestException ex)
    {
        return Results.Json(
            new { error = ex.Error, message = ex.Message },
            statusCode: ex.StatusCode);
    }
    catch (ArgumentException ex)
    {
        return Results.Json(
            new { error = "invalid_status", message = ex.Message },
            statusCode: StatusCodes.Status400BadRequest);
    }
}).RequireAuthorization();

app.MapGet("/api/me", [Authorize] (ClaimsPrincipal user) =>
{
    static string? FirstClaim(ClaimsPrincipal principal, params string[] claimTypes)
    {
        foreach (var claimType in claimTypes)
        {
            var value = principal.FindFirstValue(claimType);
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return null;
    }

    var identityName = user.Identity?.Name;
    var nameClaim = FirstClaim(user, "name", ClaimTypes.Name);
    var email = FirstClaim(
        user,
        "preferred_username",
        "email",
        ClaimTypes.Email,
        "upn",
        ClaimTypes.Upn,
        "unique_name");
    var objectId = FirstClaim(
        user,
        "oid",
        "http://schemas.microsoft.com/identity/claims/objectidentifier",
        ClaimTypes.NameIdentifier,
        "sub");
    var tenantId = FirstClaim(
        user,
        "tid",
        "http://schemas.microsoft.com/identity/claims/tenantid",
        "tenant_id");

    // Identity.Name is often UPN/email in Entra; prefer a real display name when available.
    var displayName = nameClaim;
    if (string.IsNullOrWhiteSpace(displayName) && !string.IsNullOrWhiteSpace(identityName) && !identityName.Contains('@'))
    {
        displayName = identityName;
    }

    email ??= identityName?.Contains('@', StringComparison.Ordinal) == true ? identityName : null;

    return Results.Ok(new
    {
        name = displayName,
        email,
        objectId,
        tenantId,
    });
});

app.MapFallbackToFile("index.html");

app.Run();

static async Task<IResult> MapTestBenchCall<T>(Func<Task<T>> action)
{
    try
    {
        var result = await action();
        return result is IResult http ? http : Results.Ok(result);
    }
    catch (Exception ex)
    {
        return MapTestBenchError(ex);
    }
}

static IResult MapTestBenchError(Exception ex) => ex switch
{
    TestBenchDisabledException or TestBenchWorkflowsDisabledException => Results.Json(
        new CleatErrorResponse { Error = "not_found", Message = ex.Message },
        statusCode: StatusCodes.Status404NotFound),
    ChatUnavailableException unavailable => Results.Json(
        new CleatErrorResponse { Error = "llm_unavailable", Message = unavailable.Message },
        statusCode: StatusCodes.Status503ServiceUnavailable),
    PromptLibraryForbiddenException forbidden => Results.Json(
        new CleatErrorResponse { Error = "forbidden", Message = forbidden.Message },
        statusCode: StatusCodes.Status403Forbidden),
    ArgumentException argument => Results.Json(
        new CleatErrorResponse { Error = "invalid_test_bench", Message = argument.Message },
        statusCode: StatusCodes.Status400BadRequest),
    _ when ex is CleatNotConfiguredException or CleatUpstreamException => MapCleatError(ex),
    _ => Results.Json(
        new CleatErrorResponse { Error = "cleat_upstream_error", Message = "Request failed." },
        statusCode: StatusCodes.Status502BadGateway),
};

static async Task<IResult> MapPromptLibraryCall<T>(Func<Task<T>> action)
{
    try
    {
        var result = await action();
        return result is IResult http ? http : Results.Ok(result);
    }
    catch (PromptLibraryForbiddenException ex)
    {
        return Results.Json(
            new CleatErrorResponse { Error = "forbidden", Message = ex.Message },
            statusCode: StatusCodes.Status403Forbidden);
    }
    catch (KeyNotFoundException ex)
    {
        return Results.Json(
            new CleatErrorResponse { Error = "cleat_not_found", Message = ex.Message },
            statusCode: StatusCodes.Status404NotFound);
    }
    catch (ArgumentException ex)
    {
        return Results.Json(
            new CleatErrorResponse { Error = "invalid_prompt", Message = ex.Message },
            statusCode: StatusCodes.Status400BadRequest);
    }
    catch (Exception ex) when (ex is CleatNotConfiguredException or CleatUpstreamException)
    {
        return MapCleatError(ex);
    }
}

static IResult MapCleatError(Exception ex) => ex switch
{
    CleatNotConfiguredException => Results.Json(
        new CleatErrorResponse
        {
            Error = "cleat_api_key_missing",
            Message = CleatNotConfiguredException.UserMessage,
        },
        statusCode: StatusCodes.Status503ServiceUnavailable),
    CleatUpstreamException { StatusCode: 404 } upstream => Results.Json(
        new CleatErrorResponse { Error = upstream.ErrorCode, Message = upstream.Message },
        statusCode: StatusCodes.Status404NotFound),
    CleatUpstreamException { StatusCode: 503 or 504 } upstream => Results.Json(
        new CleatErrorResponse { Error = upstream.ErrorCode, Message = upstream.Message },
        statusCode: upstream.StatusCode),
    CleatUpstreamException upstream => Results.Json(
        new CleatErrorResponse { Error = upstream.ErrorCode, Message = upstream.Message },
        statusCode: StatusCodes.Status502BadGateway),
    _ => Results.Json(
        new CleatErrorResponse
        {
            Error = "cleat_upstream_error",
            Message = "CLEATUS request failed.",
        },
        statusCode: StatusCodes.Status502BadGateway),
};
