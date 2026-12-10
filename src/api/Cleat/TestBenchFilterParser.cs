using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Intranet.Api.Cleat;

public static class TestBenchFilterParser
{
    public const int RequestTextMax = 2_000;
    public const int LabelMax = 80;
    public const int RationaleMax = 400;

    public static readonly IReadOnlyList<string> NoticeTypes =
    [
        "presolicitation", "solicitation", "sources-sought", "combined", "forecast",
        "pre-forecast", "subcontract", "award-notice", "special-notice", "bundle",
        "sale-of-surplus", "justification", "custom", "event",
    ];

    private static readonly HashSet<string> AllowedFilterKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "query", "naics_codes", "naicscodes", "naicsCodes",
        "agencies", "states", "set_asides", "setasides", "setAsides",
        "notice_type", "noticetype", "noticeType",
        "posted_since", "postedsince", "postedSince",
        "due_before", "duebefore", "dueBefore",
        "min_score", "minscore", "minScore",
        "status",
    };

    private static readonly HashSet<string> UsStates = new(StringComparer.OrdinalIgnoreCase)
    {
        "AL", "AK", "AZ", "AR", "CA", "CO", "CT", "DE", "FL", "GA", "HI", "ID", "IL", "IN", "IA",
        "KS", "KY", "LA", "ME", "MD", "MA", "MI", "MN", "MS", "MO", "MT", "NE", "NV", "NH", "NJ",
        "NM", "NY", "NC", "ND", "OH", "OK", "OR", "PA", "RI", "SC", "SD", "TN", "TX", "UT", "VT",
        "VA", "WA", "WV", "WI", "WY", "DC",
    };

    private static readonly Regex NaicsPattern = new("^[0-9]{6}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex DatePattern = new(
        @"^\d{4}-\d{2}-\d{2}(T\d{2}:\d{2}:\d{2}(\.\d+)?Z?)?$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static string RequireRequestText(string? raw)
    {
        var text = raw?.Trim() ?? "";
        if (text.Length == 0)
        {
            throw new ArgumentException("Describe the work you want to find.");
        }

        return text.Length <= RequestTextMax ? text : text[..RequestTextMax];
    }

    public static (IReadOnlyList<TestBenchVariationDto> Variations, IReadOnlyList<string> Warnings) ParseLlmJson(
        string content,
        int take)
    {
        var json = UnwrapJson(content);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("The model did not return a JSON object of search variations.");
        }

        JsonElement list = default;
        foreach (var name in new[] { "variations", "results", "items" })
        {
            if (root.TryGetProperty(name, out var candidate) && candidate.ValueKind == JsonValueKind.Array)
            {
                list = candidate;
                break;
            }
        }

        if (list.ValueKind != JsonValueKind.Array)
        {
            throw new ArgumentException("The model did not return a variations array.");
        }

        var warnings = new List<string>();
        var items = new List<TestBenchVariationDto>();
        var index = 0;
        foreach (var element in list.EnumerateArray())
        {
            if (items.Count >= take)
            {
                break;
            }

            index++;
            var parsed = ParseVariation(element, index);
            warnings.AddRange(parsed.Warnings);
            items.Add(parsed);
        }

        if (items.Count == 0)
        {
            throw new ArgumentException("The model returned no usable search variations.");
        }

        return (items, warnings);
    }

    public static TestBenchVariationDto ParseVariation(JsonElement element, int index)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return new TestBenchVariationDto
            {
                Label = $"Variation {index}",
                Filters = new TestBenchFilterDto(),
                Warnings = ["Variation was not a JSON object."],
            };
        }

        string? label = null;
        string? rationale = null;
        JsonElement filters = default;
        var extra = new List<string>();
        foreach (var property in element.EnumerateObject())
        {
            if (property.NameEquals("label") || property.NameEquals("title") || property.NameEquals("name"))
            {
                label = property.Value.GetString();
            }
            else if (property.NameEquals("rationale") || property.NameEquals("reason") || property.NameEquals("why"))
            {
                rationale = property.Value.GetString();
            }
            else if (property.NameEquals("filters") && property.Value.ValueKind == JsonValueKind.Object)
            {
                filters = property.Value;
            }
            else if (!property.NameEquals("warnings"))
            {
                extra.Add(property.Name);
            }
        }

        TestBenchFilterDto filtersDto;
        IReadOnlyList<string> filterWarnings;
        if (filters.ValueKind == JsonValueKind.Object)
        {
            (filtersDto, filterWarnings) = ParseFilters(filters);
        }
        else
        {
            filtersDto = new TestBenchFilterDto();
            filterWarnings = ["Missing filters object."];
        }

        var warnings = filterWarnings.ToList();
        if (extra.Count > 0)
        {
            warnings.Add($"Ignored unknown variation fields: {string.Join(", ", extra)}.");
        }

        var title = string.IsNullOrWhiteSpace(label) ? $"Variation {index}" : label.Trim();
        if (title.Length > LabelMax)
        {
            title = title[..LabelMax];
        }

        var note = string.IsNullOrWhiteSpace(rationale) ? null : rationale.Trim();
        if (note is { Length: > RationaleMax })
        {
            note = note[..RationaleMax];
        }

        return new TestBenchVariationDto
        {
            Label = title,
            Rationale = note,
            Filters = filtersDto,
            Warnings = warnings,
        };
    }

    public static (TestBenchFilterDto Filters, IReadOnlyList<string> Warnings) ParseFilters(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return (new TestBenchFilterDto(), ["Filters were not a JSON object."]);
        }

        var warnings = new List<string>();
        string? query = null;
        string? naics = null;
        string? agencies = null;
        string? states = null;
        string? setAsides = null;
        string? noticeType = null;
        string? postedSince = null;
        string? dueBefore = null;
        double? minScore = null;
        string? status = null;

        foreach (var property in root.EnumerateObject())
        {
            if (!AllowedFilterKeys.Contains(property.Name))
            {
                warnings.Add($"Dropped unknown filter '{property.Name}'.");
                continue;
            }

            var key = NormalizeKey(property.Name);
            var raw = ReadValue(property.Value);
            switch (key)
            {
                case "query":
                    query = EmptyToNull(raw);
                    break;
                case "naics_codes":
                    (naics, var naicsWarnings) = SanitizeNaics(raw);
                    warnings.AddRange(naicsWarnings);
                    break;
                case "agencies":
                    agencies = EmptyToNull(raw);
                    break;
                case "states":
                    (states, var stateWarnings) = SanitizeStates(raw);
                    warnings.AddRange(stateWarnings);
                    break;
                case "set_asides":
                    setAsides = EmptyToNull(raw);
                    break;
                case "notice_type":
                    (noticeType, var noticeWarning) = SanitizeNoticeType(raw);
                    if (noticeWarning is not null)
                    {
                        warnings.Add(noticeWarning);
                    }

                    break;
                case "posted_since":
                    (postedSince, var postedWarning) = SanitizeDate(raw, "posted_since");
                    if (postedWarning is not null)
                    {
                        warnings.Add(postedWarning);
                    }

                    break;
                case "due_before":
                    (dueBefore, var dueWarning) = SanitizeDate(raw, "due_before");
                    if (dueWarning is not null)
                    {
                        warnings.Add(dueWarning);
                    }

                    break;
                case "min_score":
                    (minScore, var scoreWarning) = SanitizeScore(property.Value, raw);
                    if (scoreWarning is not null)
                    {
                        warnings.Add(scoreWarning);
                    }

                    break;
                case "status":
                    (status, var statusWarning) = SanitizeStatus(raw);
                    if (statusWarning is not null)
                    {
                        warnings.Add(statusWarning);
                    }

                    break;
            }
        }

        return (new TestBenchFilterDto
        {
            Query = query,
            NaicsCodes = naics,
            Agencies = agencies,
            States = states,
            SetAsides = setAsides,
            NoticeType = noticeType,
            PostedSince = postedSince,
            DueBefore = dueBefore,
            MinScore = minScore,
            Status = status,
        }, warnings);
    }

    public static TestBenchVariationDto NormalizeVariation(TestBenchVariationDto variation, int index)
    {
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(variation.Filters));
        var parsed = ParseFilters(document.RootElement);
        var label = string.IsNullOrWhiteSpace(variation.Label) ? $"Variation {index}" : variation.Label.Trim();
        if (label.Length > LabelMax)
        {
            label = label[..LabelMax];
        }

        var rationale = string.IsNullOrWhiteSpace(variation.Rationale) ? null : variation.Rationale.Trim();
        if (rationale is { Length: > RationaleMax })
        {
            rationale = rationale[..RationaleMax];
        }

        return new TestBenchVariationDto
        {
            Label = label,
            Rationale = rationale,
            Filters = parsed.Filters,
            Warnings = parsed.Warnings,
        };
    }

    public static SavedSearchFiltersDto ToSavedSearchFilters(TestBenchFilterDto filters) =>
        new()
        {
            Query = filters.Query,
            NaicsCodes = filters.NaicsCodes,
            Agencies = filters.Agencies,
            States = filters.States,
            SetAsides = filters.SetAsides,
            NoticeTypes = filters.NoticeType,
            PostedSince = filters.PostedSince,
            DueBefore = filters.DueBefore,
            Status = filters.Status,
        };

    public static string UnwrapJson(string content)
    {
        var trimmed = content.Trim();
        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNl = trimmed.IndexOf('\n');
            if (firstNl >= 0)
            {
                trimmed = trimmed[(firstNl + 1)..];
            }

            var fence = trimmed.LastIndexOf("```", StringComparison.Ordinal);
            if (fence >= 0)
            {
                trimmed = trimmed[..fence];
            }
        }

        var start = trimmed.IndexOf('{');
        var end = trimmed.LastIndexOf('}');
        if (start >= 0 && end > start)
        {
            trimmed = trimmed[start..(end + 1)];
        }

        return trimmed.Trim();
    }

    private static string NormalizeKey(string name)
    {
        var compact = name.Replace("_", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal);
        return compact.ToLowerInvariant() switch
        {
            "query" => "query",
            "naicscodes" => "naics_codes",
            "agencies" => "agencies",
            "states" => "states",
            "setasides" => "set_asides",
            "noticetype" => "notice_type",
            "noticetypes" => "notice_type",
            "postedsince" => "posted_since",
            "duebefore" => "due_before",
            "minscore" => "min_score",
            "status" => "status",
            _ => name,
        };
    }

    private static string? ReadValue(JsonElement value) =>
        value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.ToString(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Array => string.Join(
                ",",
                value.EnumerateArray()
                    .Select(item => item.ValueKind == JsonValueKind.String ? item.GetString() : item.ToString())
                    .Where(s => !string.IsNullOrWhiteSpace(s))),
            _ => null,
        };

    public static (string? Value, IReadOnlyList<string> Warnings) SanitizeNaics(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return (null, []);
        }

        var kept = new List<string>();
        var warnings = new List<string>();
        foreach (var part in Split(raw))
        {
            if (NaicsPattern.IsMatch(part))
            {
                if (!kept.Contains(part, StringComparer.Ordinal))
                {
                    kept.Add(part);
                }
            }
            else
            {
                warnings.Add($"Dropped unknown NAICS code '{part}'.");
            }
        }

        return (kept.Count == 0 ? null : string.Join(",", kept), warnings);
    }

    public static (string? Value, IReadOnlyList<string> Warnings) SanitizeStates(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return (null, []);
        }

        var kept = new List<string>();
        var warnings = new List<string>();
        foreach (var part in Split(raw))
        {
            var code = part.ToUpperInvariant();
            if (UsStates.Contains(code))
            {
                if (!kept.Contains(code, StringComparer.OrdinalIgnoreCase))
                {
                    kept.Add(code);
                }
            }
            else
            {
                warnings.Add($"Dropped unknown state code '{part}'.");
            }
        }

        return (kept.Count == 0 ? null : string.Join(",", kept), warnings);
    }

    private static (string? Value, string? Warning) SanitizeNoticeType(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return (null, null);
        }

        var first = Split(raw).FirstOrDefault();
        if (first is null)
        {
            return (null, null);
        }

        var match = NoticeTypes.FirstOrDefault(item => string.Equals(item, first, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            return (null, $"Dropped unknown notice_type '{first}'.");
        }

        return (match, null);
    }

    private static (string? Value, string? Warning) SanitizeDate(string? raw, string field)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return (null, null);
        }

        var value = raw.Trim();
        if (DatePattern.IsMatch(value))
        {
            return (value.Length == 10 ? value : value, null);
        }

        if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
        {
            return (parsed.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), null);
        }

        return (null, $"Dropped invalid {field} '{raw}'.");
    }

    private static (double? Value, string? Warning) SanitizeScore(JsonElement element, string? raw)
    {
        double? number = null;
        if (element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out var parsed))
        {
            number = parsed;
        }
        else if (double.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var fromText))
        {
            number = fromText;
        }

        if (number is null)
        {
            return string.IsNullOrWhiteSpace(raw) ? (null, null) : (null, $"Dropped invalid min_score '{raw}'.");
        }

        if (number < 0 || number > 100)
        {
            return (null, $"Dropped min_score {number} (must be 0–100).");
        }

        return (Math.Round(number.Value, 2), null);
    }

    private static (string? Value, string? Warning) SanitizeStatus(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return (null, null);
        }

        if (string.Equals(raw.Trim(), "active", StringComparison.OrdinalIgnoreCase))
        {
            return ("active", null);
        }

        return (null, $"Dropped unsupported status '{raw}' (only 'active' is honored).");
    }

    private static IEnumerable<string> Split(string raw) =>
        raw.Split([',', ';', ' ', '|'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static string? EmptyToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
