using System.Text.Json;
using System.Text.RegularExpressions;

namespace Intranet.Api.FeatureRequests;

public static class FeatureRequestStructurer
{
    public const int TitleMaxLength = 80;

    public static readonly IReadOnlyDictionary<string, string> PageContexts = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["chat"] =
            "Chat at /knowledge. Employee ChatGPT-style knowledge chat over company documents. " +
            "Do not invent CLEATUS, sales, or lead-inspection APIs for this area.",
        ["lead"] =
            "Lead inspection at /lead-inspection. XRF readings, grids, SharePoint import, and reports. " +
            "Job deep links live under /jobs/{jobId}/multifamily-lbp. Do not invent CLEATUS APIs for this area.",
        ["sales"] =
            "Sales hub at /sales. Staff pick Bids (/opportunities, CLEATUS recommendations), Pipeline (/pipeline, pursuits plus close-out), Prompt library (/sales/prompts, CLEATUS skills and saved searches), Prompt test bench (/sales/test-bench, only when Sales__TestBench__Enabled), or Audit (/sales/audit). " +
            "This page has no CLEATUS list. Feature notes persist via POST /api/feature-requests into IntranetDb.FeatureRequests.",
        ["general"] =
            "Intranet-wide or unspecified area. Home at /. Apps: Chat (/knowledge), Lead (/lead-inspection), Sales (/sales), Feature Requests (/requests). " +
            "Feature notes persist via POST /api/feature-requests into IntranetDb.FeatureRequests.",
        ["other"] =
            "A named intranet topic that is not Chat, Lead, Sales, or General. Staff named the area in Area topic. " +
            "Feature notes persist via POST /api/feature-requests into IntranetDb.FeatureRequests. " +
            "Do not invent CLEATUS or lead-inspection APIs unless the note clearly needs them.",
        ["opportunities"] =
            "Bids at /opportunities. Live CLEATUS list from GET /api/cleat/recommendations?minScore=80 (default; also 50/60/70/90) with optional cursor paging. " +
            "Detail from GET /api/cleat/opportunities/{id}. Rows are not stored in IntranetDb. " +
            "Missing Cleat__ApiKey returns HTTP 503 with a setup message. Open in CLEATUS uses view_url when CLEATUS sends it.",
        ["pipeline"] =
            "Pipeline at /pipeline. Pursuits from GET /api/cleat/pipeline (triage / preparing / submitted / won / lost / archived). " +
            "Needs close-out means overdue: past deadline, or no deadline on file. " +
            "Close-out POST /api/cleat/pursuits/{id}/close-out writes the reason to IntranetDb.PursuitCloseouts and PursuitCloseoutHistories; " +
            "CLEATUS receives column_id looked up from GET /v1/pipeline/columns (Won/Lost) or archived. Failed writes stay local for retry and log to SalesAuditLogs.",
    };

    public static string SystemPrompt { get; } =
        """
        You turn a staff note into one intranet feature ticket.
        Reply with JSON only — no markdown fences, no commentary.
        Use exactly these string keys: title, problem, desiredBehavior, dataInvolved, acceptanceCriteria.
        title: short, one line.
        problem: what is missing or painful today.
        desiredBehavior: what should happen after the change.
        dataInvolved: name the real page, APIs, and tables from the page context (e.g. GET /api/cleat/recommendations, PursuitCloseouts). Do not invent vendors or secrets.
        acceptanceCriteria: newline-separated bullets an engineer can implement.
        """;

    public static string UserPrompt(string page, string rawText, string? areaLabel = null)
    {
        var context = PageContexts.TryGetValue(page, out var value) ? value : page;
        var areaLine = string.IsNullOrWhiteSpace(areaLabel)
            ? $"Page: {page}"
            : $"Page: {page}\nArea topic: {areaLabel.Trim()}";
        return
            $"""
            {areaLine}
            Page context: {context}
            Staff note:
            {rawText}
            """;
    }

    public static StructuredTicket FromFallback(string page, string rawText, string? areaLabel = null)
    {
        var trimmed = rawText.Trim();
        var firstLine = FirstLine(trimmed);
        var title = Truncate(firstLine, TitleMaxLength);
        var rest = trimmed.Length > firstLine.Length
            ? trimmed[firstLine.Length..].Trim()
            : string.Empty;

        var context = PageContexts.TryGetValue(page, out var value) ? value : page;
        if (!string.IsNullOrWhiteSpace(areaLabel))
        {
            context = $"Area topic: {areaLabel.Trim()}. {context}";
        }

        return new StructuredTicket
        {
            Title = title,
            Problem = string.IsNullOrEmpty(rest) ? trimmed : rest,
            DesiredBehavior = string.Empty,
            DataInvolved = context,
            AcceptanceCriteria = string.Empty,
            StructuredBy = "fallback",
        };
    }

    public static StructuredTicket? TryParseLlmJson(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return null;
        }

        var json = UnwrapJson(content);
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var title = ReadString(root, "title");
            var problem = ReadString(root, "problem");
            if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(problem))
            {
                return null;
            }

            return new StructuredTicket
            {
                Title = string.IsNullOrWhiteSpace(title) ? "Feature request" : Truncate(title.Trim(), 200),
                Problem = problem?.Trim() ?? string.Empty,
                DesiredBehavior = ReadString(root, "desiredBehavior")?.Trim() ?? string.Empty,
                DataInvolved = ReadString(root, "dataInvolved")?.Trim() ?? string.Empty,
                AcceptanceCriteria = ReadString(root, "acceptanceCriteria")?.Trim() ?? string.Empty,
                StructuredBy = "llm",
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string UnwrapJson(string content)
    {
        var trimmed = content.Trim();
        var fenced = Regex.Match(
            trimmed,
            @"```(?:json)?\s*([\s\S]*?)```",
            RegexOptions.IgnoreCase);
        if (fenced.Success)
        {
            return fenced.Groups[1].Value.Trim();
        }

        var start = trimmed.IndexOf('{');
        var end = trimmed.LastIndexOf('}');
        if (start >= 0 && end > start)
        {
            return trimmed[start..(end + 1)];
        }

        return trimmed;
    }

    private static string? ReadString(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Array => string.Join(
                "\n",
                value.EnumerateArray()
                    .Select(item => item.ValueKind == JsonValueKind.String ? item.GetString() : item.ToString())
                    .Where(text => !string.IsNullOrWhiteSpace(text))),
            JsonValueKind.Null => null,
            _ => value.ToString(),
        };
    }

    private static string FirstLine(string text)
    {
        var breakAt = text.IndexOfAny(['\r', '\n']);
        return breakAt < 0 ? text : text[..breakAt].Trim();
    }

    private static string Truncate(string text, int max)
    {
        if (text.Length <= max)
        {
            return text;
        }

        return text[..max].TrimEnd();
    }
}
