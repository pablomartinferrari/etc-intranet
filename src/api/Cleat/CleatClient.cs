using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Intranet.Api.Cleat;

public sealed partial class CleatClient(
    HttpClient http,
    IOptions<CleatOptions> options,
    ILogger<CleatClient> logger,
    IMemoryCache cache)
{
    public static readonly TimeSpan ReadCacheDuration = TimeSpan.FromMinutes(3);

    private const int MaxAttempts = 4;
    private static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(5);

    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    private readonly CleatOptions _options = options.Value;

    public bool HasApiKey => _options.HasApiKey;

    public async Task<RecommendationListDto> GetRecommendationsAsync(
        double minScore,
        int limit,
        string? cursor,
        CancellationToken cancellationToken)
    {
        EnsureConfigured();

        var query = new Dictionary<string, string?>
        {
            ["min_score"] = minScore.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
            ["limit"] = limit.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        if (!string.IsNullOrWhiteSpace(cursor))
        {
            query["cursor"] = cursor;
        }

        using var document = await SendAsync(
            HttpMethod.Get,
            QueryHelpers.AddQueryString("v1/recommendations", query),
            body: null,
            cancellationToken);
        return CleatJsonMapper.MapRecommendations(document.RootElement.Clone(), _options.AppBaseUrl);
    }

    public async Task<OpportunityDto?> GetOpportunityAsync(string opportunityId, CancellationToken cancellationToken)
    {
        EnsureConfigured();

        if (!IsValidOpportunityId(opportunityId))
        {
            return null;
        }

        using var document = await SendAsync(
            HttpMethod.Get,
            "v1/opportunities/" + Uri.EscapeDataString(opportunityId),
            body: null,
            cancellationToken);
        return CleatJsonMapper.TryMapOpportunity(document.RootElement.Clone(), _options.AppBaseUrl);
    }

    public async Task<PursuitListDto> SearchPipelineAsync(
        string? status,
        string? cursor,
        int limit,
        CancellationToken cancellationToken)
    {
        EnsureConfigured();

        var query = new Dictionary<string, string?>
        {
            ["limit"] = limit.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        if (!string.IsNullOrWhiteSpace(status))
        {
            query["status"] = status;
        }

        if (!string.IsNullOrWhiteSpace(cursor))
        {
            query["cursor"] = cursor;
        }

        using var document = await SendAsync(
            HttpMethod.Get,
            QueryHelpers.AddQueryString("v1/pipeline/search", query),
            body: null,
            cancellationToken);
        return CleatJsonMapper.MapPipelineSearch(document.RootElement.Clone(), _options.AppBaseUrl);
    }

    public async Task<IReadOnlyList<PipelineColumnDto>> GetPipelineColumnsAsync(CancellationToken cancellationToken)
    {
        EnsureConfigured();

        using var document = await SendAsync(
            HttpMethod.Get,
            "v1/pipeline/columns",
            body: null,
            cancellationToken);
        return CleatJsonMapper.MapPipelineColumns(document.RootElement.Clone());
    }

    /// <summary>
    /// Parses the GET /v1/pursuits/{id} envelope <c>{ pursuit, contract_summary, recent_activity, view_url }</c>.
    /// Not used on pipeline dashboard load (that would be one call per pursuit). Kept for later steps.
    /// </summary>
    public async Task<PursuitDto?> GetPursuitAsync(string pursuitId, CancellationToken cancellationToken)
    {
        EnsureConfigured();

        if (!IsValidOpportunityId(pursuitId))
        {
            return null;
        }

        using var document = await SendAsync(
            HttpMethod.Get,
            "v1/pursuits/" + Uri.EscapeDataString(pursuitId),
            body: null,
            cancellationToken);
        return CleatJsonMapper.TryMapPursuit(document.RootElement.Clone(), _options.AppBaseUrl);
    }

    public async Task<CleatKeyStatusDto> GetKeyStatusAsync(CancellationToken cancellationToken)
    {
        if (!_options.HasApiKey)
        {
            return new CleatKeyStatusDto
            {
                Configured = false,
                Message = CleatNotConfiguredException.UserMessage,
            };
        }

        try
        {
            using var document = await SendAsync(
                HttpMethod.Get,
                "v1/security/settings",
                body: null,
                cancellationToken);
            return CleatJsonMapper.MapApiKeyStatus(document.RootElement.Clone(), DateTimeOffset.UtcNow);
        }
        catch (CleatUpstreamException ex)
        {
            logger.LogInformation(
                "CLEATUS key-expiry probe skipped ({Code}). GET /v1/profile has no expiry; /v1/security/settings needs Owner or Admin.",
                ex.ErrorCode);
            return new CleatKeyStatusDto { Configured = true, ExpiryAvailable = false };
        }
    }

    public async Task UpdatePursuitAsync(
        string pursuitId,
        string? columnId,
        bool? archived,
        CancellationToken cancellationToken)
    {
        EnsureConfigured();

        if (!IsValidOpportunityId(pursuitId))
        {
            throw new CleatUpstreamException("Pursuit id looks invalid.", 400, "invalid_pursuit_id");
        }

        var payload = new System.Text.Json.Nodes.JsonObject();
        if (!string.IsNullOrWhiteSpace(columnId))
        {
            payload["column_id"] = columnId;
        }

        if (archived is not null)
        {
            payload["archived"] = archived.Value;
        }

        using var document = await SendAsync(
            HttpMethod.Patch,
            "v1/pursuits/" + Uri.EscapeDataString(pursuitId),
            payload.ToJsonString(),
            cancellationToken);
    }

    public static bool IsValidOpportunityId(string? opportunityId) =>
        !string.IsNullOrWhiteSpace(opportunityId) && OpportunityIdPattern().IsMatch(opportunityId);

    private void EnsureConfigured()
    {
        if (!_options.HasApiKey)
        {
            throw new CleatNotConfiguredException();
        }
    }

    private async Task<JsonDocument> SendAsync(
        HttpMethod method,
        string relativeUrl,
        string? body,
        CancellationToken cancellationToken)
    {
        var cacheKey = "cleat:" + method.Method + ":" + relativeUrl;
        if (method == HttpMethod.Get
            && cache.TryGetValue(cacheKey, out string? cachedJson)
            && !string.IsNullOrWhiteSpace(cachedJson))
        {
            return JsonDocument.Parse(cachedJson, ParseOptions);
        }

        Exception? lastTransport = null;
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            using var request = new HttpRequestMessage(method, relativeUrl);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.TryAddWithoutValidation("X-Api-Key", _options.TrimmedApiKey);
            if (body is not null)
            {
                request.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
            }

            HttpResponseMessage response;
            try
            {
                response = await http.SendAsync(request, cancellationToken);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning("CLEATUS request timed out for {Path}", SafePath(relativeUrl));
                throw new CleatUpstreamException("CLEATUS did not respond in time. Try again in a moment.", 504, "cleat_timeout");
            }
            catch (HttpRequestException ex)
            {
                logger.LogWarning(ex, "CLEATUS request failed for {Path}", SafePath(relativeUrl));
                throw new CleatUpstreamException("Could not reach CLEATUS. Check network access to api.cleat.ai.", 502);
            }

            using (response)
            {
                var status = (int)response.StatusCode;
                var json = await response.Content.ReadAsStringAsync(cancellationToken);
                if (status == 429 || status >= 500)
                {
                    lastTransport = TranslateFailure(response, json);
                    if (attempt == MaxAttempts - 1)
                    {
                        throw lastTransport;
                    }

                    var delay = ReadRetryAfter(response) ?? TimeSpan.FromMilliseconds(200 * Math.Pow(2, attempt));
                    if (delay > MaxRetryAfter)
                    {
                        delay = MaxRetryAfter;
                    }

                    logger.LogWarning(
                        "CLEATUS returned {Status} for {Path}; retrying in {DelayMs}ms (attempt {Attempt}/{Max})",
                        status,
                        SafePath(relativeUrl),
                        (int)delay.TotalMilliseconds,
                        attempt + 1,
                        MaxAttempts);
                    await Task.Delay(delay, cancellationToken);
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw TranslateFailure(response, json);
                }

                if (string.IsNullOrWhiteSpace(json))
                {
                    json = "{}";
                }

                JsonDocument document;
                try
                {
                    document = JsonDocument.Parse(json, ParseOptions);
                }
                catch (JsonException ex)
                {
                    logger.LogWarning(ex, "CLEATUS returned non-JSON for {Path}", SafePath(relativeUrl));
                    throw new CleatUpstreamException("CLEATUS returned a response that was not valid JSON.", 502);
                }

                if (method == HttpMethod.Get)
                {
                    cache.Set(cacheKey, json, ReadCacheDuration);
                }

                return document;
            }
        }

        throw lastTransport ?? new CleatUpstreamException("CLEATUS request failed.", 502);
    }

    private CleatUpstreamException TranslateFailure(HttpResponseMessage response, string json)
    {
        var status = (int)response.StatusCode;
        var (code, message) = ReadErrorPayload(json);

        if (LooksExpired(code, message) || LooksExpired(code, json))
        {
            logger.LogWarning("CLEATUS reported an expired API key with status {Status}", status);
            return new CleatUpstreamException(
                "CLEATUS API key expired, renew in CLEATUS and update Key Vault",
                502,
                "api_key_expired");
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return new CleatUpstreamException("Not found in CLEATUS.", 404, "cleat_not_found");
        }

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            logger.LogWarning("CLEATUS rejected the API key with status {Status}", status);
            return new CleatUpstreamException(
                "CLEATUS rejected the configured API key. Confirm Cleat__ApiKey is valid.",
                502,
                "cleat_unauthorized");
        }

        if (status == 429)
        {
            logger.LogWarning("CLEATUS rate-limited the request");
            return new CleatUpstreamException(
                "CLEATUS rate limit reached (about 100 reads/min). Wait and refresh.",
                503,
                "cleat_rate_limited");
        }

        logger.LogWarning("CLEATUS returned status {Status} for a request", status);
        return new CleatUpstreamException(
            string.IsNullOrWhiteSpace(message)
                ? $"CLEATUS returned HTTP {status}. Try again later."
                : message,
            status >= 500 ? 502 : 502,
            string.IsNullOrWhiteSpace(code) ? "cleat_upstream_error" : code);
    }

    private static (string? Code, string? Message) ReadErrorPayload(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return (null, null);
        }

        try
        {
            using var document = JsonDocument.Parse(json, ParseOptions);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return (null, null);
            }

            string? code = null;
            string? message = null;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.NameEquals("code") && property.Value.ValueKind == JsonValueKind.String)
                {
                    code = property.Value.GetString();
                }
                else if (property.NameEquals("message") && property.Value.ValueKind == JsonValueKind.String)
                {
                    message = property.Value.GetString();
                }
            }

            return (code, message);
        }
        catch (JsonException)
        {
            return (null, json);
        }
    }

    private static bool LooksExpired(string? code, string? text)
    {
        if (string.Equals(code, "api_key_expired", StringComparison.OrdinalIgnoreCase)
            || string.Equals(code, "expired_key", StringComparison.OrdinalIgnoreCase)
            || string.Equals(code, "api_key_expired_error", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        return text.Contains("api_key_expired", StringComparison.OrdinalIgnoreCase)
            || text.Contains("api key expired", StringComparison.OrdinalIgnoreCase)
            || text.Contains("expired api key", StringComparison.OrdinalIgnoreCase);
    }

    private static TimeSpan? ReadRetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        if (header is null)
        {
            return null;
        }

        if (header.Delta is { } delta)
        {
            return delta < TimeSpan.Zero ? TimeSpan.Zero : delta;
        }

        if (header.Date is { } date)
        {
            var wait = date - DateTimeOffset.UtcNow;
            return wait < TimeSpan.Zero ? TimeSpan.Zero : wait;
        }

        return null;
    }

    private static string SafePath(string relativeUrl)
    {
        var q = relativeUrl.IndexOf('?', StringComparison.Ordinal);
        return q < 0 ? relativeUrl : relativeUrl[..q];
    }

    // OpenAPI: contract_*, forecast_*, and pursuit IDs (pur_*).
    [GeneratedRegex("^[A-Za-z0-9_-]{1,200}$", RegexOptions.CultureInvariant)]
    private static partial Regex OpportunityIdPattern();
}
