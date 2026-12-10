using System.Globalization;
using System.Text.Json;

namespace Intranet.Api.Cleat;

/// <summary>
/// Maps live CLEATUS REST shapes from GET /api/openapi.json: recommendations
/// <c>results[]</c> with <c>recommendation_reason</c>, <c>view_url</c>, <c>pursuit_view_url</c>,
/// <c>cursor</c>/<c>has_more</c>; pipeline search <c>results[]</c> with <c>outcome</c>,
/// <c>due_date</c>, <c>view_url</c>; pursuit GET envelope
/// <c>{ pursuit, contract_summary, recent_activity, view_url }</c>;
/// columns <c>{ columns: [{ id, title, position }] }</c>.
/// Unknown or oddly-typed fields are ignored rather than throwing.
/// </summary>
public static class CleatJsonMapper
{
    public static RecommendationListDto MapRecommendations(JsonElement root, string appBaseUrl)
    {
        var items = new List<OpportunityDto>();
        foreach (var element in EnumerateItems(root))
        {
            var mapped = TryMapOpportunity(element, appBaseUrl);
            if (mapped is not null)
            {
                items.Add(mapped);
            }
        }

        return new RecommendationListDto
        {
            Items = items,
            HasMore = ReadBool(IndexObject(root), "hasmore", "has_more") ?? false,
            NextCursor = ReadString(IndexObject(root), "cursor", "nextcursor", "next_cursor"),
        };
    }

    public static OpportunityDto? TryMapOpportunity(JsonElement root, string appBaseUrl)
    {
        if (root.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        var fields = FlattenOpportunity(root);
        var id = ReadString(fields, "id", "opportunityid", "opportunity_id", "contractid", "contract_id");
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        return new OpportunityDto
        {
            Id = id,
            Title = ReadString(fields, "title", "pursuittitle", "pursuit_title", "name"),
            Agency = FirstNonBlank(
                ReadString(fields, "agencyname", "agency_name", "agency"),
                ReadString(fields, "agencyorgname", "agency_org_name")),
            Naics = ReadNaics(fields),
            Score = ReadScore(fields),
            PostedDate = ReadString(fields, "posteddate", "posted_date"),
            DeadlineDate = ReadString(fields, "deadlinedate", "deadline_date", "duedate", "due_date"),
            SolicitationNumber = ReadString(fields, "solicitationnumber", "solicitation_number"),
            SetAside = FirstNonBlank(
                ReadString(fields, "setasidedescription", "set_aside_description"),
                ReadString(fields, "typeofsetasidedescription", "type_of_set_aside_description"),
                ReadString(fields, "typeofsetaside", "type_of_set_aside", "setaside", "set_aside")),
            Summary = ReadString(fields, "summary"),
            Overview = ReadString(fields, "overview"),
            Description = ReadString(fields, "description"),
            ResponseType = ReadString(fields, "responsetype", "response_type"),
            OpportunityType = ReadString(fields, "type", "opportunitytype", "opportunity_type", "noticetype", "notice_type"),
            PlaceOfPerformance = ReadPlace(fields),
            MatchReason = ReadString(
                fields,
                "recommendationreason",
                "recommendation_reason",
                "matchreason",
                "match_reason",
                "fitrationale",
                "fit_rationale"),
            InPipeline = ReadBool(fields, "inpipeline", "in_pipeline"),
            CleatusUrl = ResolveCleatusUrl(fields, id, appBaseUrl, pursuitFallback: false),
            SourceUrl = FirstNonBlank(
                ReadString(fields, "sourceurl", "source_url", "providerurl", "provider_url"),
                ReadString(fields, "publicurl", "public_url")),
        };
    }

    public static string BuildCleatusUrl(string opportunityId, string appBaseUrl)
    {
        var origin = string.IsNullOrWhiteSpace(appBaseUrl) ? "https://www.cleat.ai" : appBaseUrl.TrimEnd('/');
        return $"{origin}/dashboard/contracts/{Uri.EscapeDataString(opportunityId)}";
    }

    public static string BuildCleatusPursuitUrl(string pursuitId, string appBaseUrl)
    {
        var origin = string.IsNullOrWhiteSpace(appBaseUrl) ? "https://www.cleat.ai" : appBaseUrl.TrimEnd('/');
        return $"{origin}/dashboard/pipeline/{Uri.EscapeDataString(pursuitId)}";
    }

    public static PursuitListDto MapPipelineSearch(JsonElement root, string appBaseUrl)
    {
        var items = new List<PursuitDto>();
        foreach (var element in EnumerateItems(root))
        {
            var mapped = TryMapPursuit(element, appBaseUrl);
            if (mapped is not null)
            {
                items.Add(mapped);
            }
        }

        return new PursuitListDto
        {
            Items = items,
            HasMore = ReadBool(IndexObject(root), "hasmore", "has_more") ?? false,
            NextCursor = ReadString(IndexObject(root), "cursor", "nextcursor", "next_cursor"),
        };
    }

    public static SkillListDto MapSkills(JsonElement root)
    {
        JsonElement payload = root;
        if (root.ValueKind == JsonValueKind.Object && TryGetIgnoreCase(root, "skill", out var wrapped)
            && wrapped.ValueKind == JsonValueKind.Object)
        {
            payload = wrapped;
        }

        var items = new List<SkillDto>();
        if (payload.ValueKind == JsonValueKind.Object
            && TryGetIgnoreCase(payload, "id", out _)
            && !TryGetIgnoreCase(payload, "results", out _)
            && !TryGetIgnoreCase(payload, "categories", out _))
        {
            var one = TryMapSkill(payload);
            if (one is not null)
            {
                items.Add(one);
            }
        }
        else
        {
            foreach (var element in EnumerateItems(payload.ValueKind == JsonValueKind.Undefined ? root : payload))
            {
                var mapped = TryMapSkill(element);
                if (mapped is not null)
                {
                    items.Add(mapped);
                }
            }
        }

        var categories = new List<SkillCategoryDto>();
        if (root.ValueKind == JsonValueKind.Object
            && TryGetIgnoreCase(root, "categories", out var cats)
            && cats.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in cats.EnumerateArray())
            {
                var fields = IndexObject(item);
                var id = ReadString(fields, "id");
                var name = ReadString(fields, "name", "title") ?? id;
                if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(name))
                {
                    categories.Add(new SkillCategoryDto { Id = id, Name = name });
                }
            }
        }

        return new SkillListDto
        {
            Items = items,
            Categories = categories,
            HasMore = ReadBool(IndexObject(root), "hasmore", "has_more") ?? false,
            NextCursor = ReadString(IndexObject(root), "cursor", "nextcursor", "next_cursor"),
        };
    }

    public static SkillDto? TryMapSkill(JsonElement root)
    {
        if (root.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        if (TryGetIgnoreCase(root, "skill", out var wrapped) && wrapped.ValueKind == JsonValueKind.Object)
        {
            root = wrapped;
        }

        var fields = IndexObject(root);
        var id = ReadString(fields, "id", "skillid", "skill_id");
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        return new SkillDto
        {
            Id = id,
            Title = ReadString(fields, "title", "name"),
            PromptText = ReadString(fields, "prompttext", "prompt_text", "prompt"),
            CategoryId = ReadString(fields, "categoryid", "category_id"),
            IsShared = ReadBool(fields, "isshared", "is_shared") ?? false,
            IsFavorite = ReadBool(fields, "isfavorite", "is_favorite") ?? false,
            IsOwnedByMe = ReadBool(fields, "isownedbyme", "is_owned_by_me") ?? false,
            CleatusUrl = ReadString(fields, "viewurl", "view_url"),
        };
    }

    public static SavedSearchListDto MapSavedSearches(JsonElement root)
    {
        JsonElement payload = root;
        if (root.ValueKind == JsonValueKind.Object
            && TryGetIgnoreCase(root, "saved_search", out var wrapped)
            && wrapped.ValueKind == JsonValueKind.Object)
        {
            payload = wrapped;
        }

        var items = new List<SavedSearchDto>();
        if (payload.ValueKind == JsonValueKind.Object
            && TryGetIgnoreCase(payload, "id", out _)
            && !TryGetIgnoreCase(payload, "results", out _))
        {
            var one = TryMapSavedSearch(payload);
            if (one is not null)
            {
                items.Add(one);
            }
        }
        else
        {
            foreach (var element in EnumerateItems(payload.ValueKind == JsonValueKind.Undefined ? root : payload))
            {
                var mapped = TryMapSavedSearch(element);
                if (mapped is not null)
                {
                    items.Add(mapped);
                }
            }
        }

        return new SavedSearchListDto
        {
            Items = items,
            HasMore = ReadBool(IndexObject(root), "hasmore", "has_more") ?? false,
            NextCursor = ReadString(IndexObject(root), "cursor", "nextcursor", "next_cursor"),
        };
    }

    public static SavedSearchDto? TryMapSavedSearch(JsonElement root)
    {
        if (root.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        if (TryGetIgnoreCase(root, "saved_search", out var wrapped) && wrapped.ValueKind == JsonValueKind.Object)
        {
            root = wrapped;
        }

        var fields = IndexObject(root);
        var id = ReadString(fields, "id", "savedsearchid", "saved_search_id");
        var name = ReadString(fields, "name", "title");
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        SavedSearchFiltersDto filters = new();
        if (TryGetIgnoreCase(root, "filters", out var filterElement) && filterElement.ValueKind == JsonValueKind.Object)
        {
            filters = MapSavedSearchFilters(filterElement);
        }

        return new SavedSearchDto
        {
            Id = id,
            Name = name,
            Filters = filters,
            NotificationsEnabled = ReadBool(fields, "notificationsenabled", "notifications_enabled") ?? false,
            DeliveryCadence = ReadString(fields, "deliverycadence", "delivery_cadence"),
            CleatusUrl = ReadString(fields, "viewurl", "view_url"),
        };
    }

    public static SavedSearchFiltersDto MapSavedSearchFilters(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return new SavedSearchFiltersDto();
        }

        var fields = IndexObject(root);
        return new SavedSearchFiltersDto
        {
            Query = ReadFilterValue(fields, "query"),
            NaicsCodes = ReadFilterValue(fields, "naics_codes", "naicscodes", "naics"),
            SetAsides = ReadFilterValue(fields, "set_asides", "setasides", "set_aside"),
            Agencies = ReadFilterValue(fields, "agencies", "agency"),
            States = ReadFilterValue(fields, "states", "state"),
            ContractSources = ReadFilterValue(fields, "contract_sources", "contractsources"),
            PostedSince = ReadFilterValue(fields, "posted_since", "postedsince"),
            DueBefore = ReadFilterValue(fields, "due_before", "duebefore"),
            Status = ReadFilterValue(fields, "status"),
            NoticeTypes = ReadFilterValue(fields, "notice_types", "noticetypes", "notice_type"),
            SortBy = ReadFilterValue(fields, "sort_by", "sortby"),
        };
    }

    public static RecommendationListDto MapOpportunitySearch(JsonElement root, string appBaseUrl) =>
        MapRecommendations(root, appBaseUrl);

    public static TestBenchCreditDto MapCredits(JsonElement root)
    {
        var fields = IndexObject(root);
        return new TestBenchCreditDto
        {
            UsedCredits = ReadNumber(fields, "used_credits") ?? 0,
            TotalCredits = ReadNumber(fields, "total_credits") ?? 0,
            RemainingCredits = ReadNumber(fields, "remaining_credits") ?? 0,
            IsOverLimit = ReadBool(fields, "isoverlimit", "is_over_limit") ?? false,
            EnforcementEnabled = ReadBool(fields, "enforcementenabled", "enforcement_enabled") ?? false,
        };
    }

    public static WorkflowListDto MapWorkflows(JsonElement root)
    {
        var items = new List<TestBenchWorkflowDto>();
        foreach (var element in EnumerateItems(root))
        {
            var fields = IndexObject(element);
            var id = ReadString(fields, "id", "workflowid", "workflow_id");
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            items.Add(new TestBenchWorkflowDto
            {
                Id = id,
                Name = ReadString(fields, "name", "title"),
                Status = ReadString(fields, "status"),
                TriggerEvent = ReadString(fields, "triggerevent", "trigger_event"),
                CleatusUrl = ReadString(fields, "viewurl", "view_url"),
            });
        }

        return new WorkflowListDto
        {
            Items = items,
            HasMore = ReadBool(IndexObject(root), "hasmore", "has_more") ?? false,
            NextCursor = ReadString(IndexObject(root), "cursor", "nextcursor", "next_cursor"),
        };
    }

    public static TestBenchWorkflowRunDto? TryMapWorkflowRun(JsonElement root)
    {
        if (root.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        if (TryGetIgnoreCase(root, "run", out var wrapped) && wrapped.ValueKind == JsonValueKind.Object)
        {
            root = wrapped;
        }

        var fields = IndexObject(root);
        var id = ReadString(fields, "id", "runid", "run_id");
        var status = ReadString(fields, "status");
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(status))
        {
            return null;
        }

        return new TestBenchWorkflowRunDto
        {
            Id = id,
            WorkflowId = ReadString(fields, "workflowid", "workflow_id"),
            Status = status,
            Error = ReadString(fields, "error", "message"),
            CleatusUrl = ReadString(fields, "viewurl", "view_url"),
            StartedAt = ReadString(fields, "startedat", "started_at"),
            CompletedAt = ReadString(fields, "completedat", "completed_at"),
        };
    }

    public static IReadOnlyList<PipelineColumnDto> MapPipelineColumns(JsonElement root)
    {
        var columns = new List<PipelineColumnDto>();
        JsonElement list = default;
        if (root.ValueKind == JsonValueKind.Array)
        {
            list = root;
        }
        else if (root.ValueKind == JsonValueKind.Object)
        {
            foreach (var name in new[] { "columns", "results", "items", "data" })
            {
                if (TryGetIgnoreCase(root, name, out var candidate) && candidate.ValueKind == JsonValueKind.Array)
                {
                    list = candidate;
                    break;
                }
            }
        }

        if (list.ValueKind != JsonValueKind.Array)
        {
            return columns;
        }

        foreach (var item in list.EnumerateArray())
        {
            var fields = IndexObject(item);
            var id = ReadString(fields, "id", "columnid", "column_id");
            var title = ReadString(fields, "title", "name") ?? id;
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

            columns.Add(new PipelineColumnDto
            {
                Id = id,
                Title = title,
                Position = (int)(ReadNumber(fields, "position") ?? 0),
            });
        }

        return columns;
    }

    public static CleatKeyStatusDto MapApiKeyStatus(JsonElement root, DateTimeOffset now)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !TryGetIgnoreCase(root, "apiKeys", out var keys)
            || keys.ValueKind != JsonValueKind.Array)
        {
            return new CleatKeyStatusDto { Configured = true, ExpiryAvailable = false };
        }

        DateTimeOffset? soonest = null;
        foreach (var item in keys.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var fields = IndexObject(item);
            if (ReadString(fields, "revokedat", "revoked_at") is not null
                || ReadString(fields, "suspendedat", "suspended_at") is not null)
            {
                continue;
            }

            var raw = ReadString(fields, "expiresat", "expires_at");
            if (raw is null || !DateTimeOffset.TryParse(raw, out var expires))
            {
                continue;
            }

            if (soonest is null || expires < soonest)
            {
                soonest = expires;
            }
        }

        if (soonest is null)
        {
            return new CleatKeyStatusDto { Configured = true, ExpiryAvailable = false };
        }

        var days = (int)Math.Ceiling((soonest.Value - now).TotalDays);
        var expired = soonest.Value <= now;
        var warn = !expired && days <= 30;
        return new CleatKeyStatusDto
        {
            Configured = true,
            Expired = expired,
            ExpiryAvailable = true,
            ExpiresAt = soonest,
            DaysUntilExpiry = days,
            WarnWithin30Days = warn,
            Message = expired
                ? "CLEATUS API key expired, renew in CLEATUS and update Key Vault"
                : warn
                    ? $"CLEATUS API key expires in {days} day(s). Renew in CLEATUS and update Key Vault."
                    : null,
        };
    }

    public static PursuitDto? TryMapPursuit(JsonElement root, string appBaseUrl)
    {
        if (root.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        var fields = FlattenPursuit(root);
        var id = ReadString(fields, "id", "pursuitid", "pursuit_id");
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        var opportunityId = ReadString(
            fields,
            "opportunityid",
            "opportunity_id",
            "contractid",
            "contract_id");
        if (string.Equals(opportunityId, id, StringComparison.OrdinalIgnoreCase)
            && id.StartsWith("pur_", StringComparison.OrdinalIgnoreCase))
        {
            opportunityId = null;
        }

        var lastActivity = ReadLatestActivity(fields)
            ?? ReadString(
                fields,
                "updatedat",
                "updated_at",
                "lastactivity",
                "last_activity",
                "lastactivityat",
                "last_activity_at",
                "modifiedat",
                "modified_at");

        var assignee = ReadAssignee(fields);
        var outcome = ReadString(fields, "outcome");
        var cleatusUrl = ResolveCleatusUrl(
            fields,
            opportunityId ?? id,
            appBaseUrl,
            pursuitFallback: string.IsNullOrWhiteSpace(opportunityId));

        return new PursuitDto
        {
            Id = id,
            OpportunityId = opportunityId,
            Title = ReadString(fields, "pursuittitle", "pursuit_title", "title", "name"),
            Agency = FirstNonBlank(
                ReadString(fields, "agencyname", "agency_name", "agency"),
                ReadString(fields, "agencyorgname", "agency_org_name")),
            Phase = ReadString(fields, "phase", "status"),
            ColumnTitle = ReadString(fields, "columntitle", "column_title"),
            Archived = ReadBool(fields, "archived", "isarchived", "is_archived") ?? false,
            Favorite = ReadBool(fields, "favorite", "isfavorite", "is_favorite"),
            DeadlineDate = ReadString(fields, "deadlinedate", "deadline_date", "duedate", "due_date"),
            PostedDate = ReadString(fields, "posteddate", "posted_date"),
            SolicitationNumber = ReadString(fields, "solicitationnumber", "solicitation_number"),
            Naics = ReadNaics(fields),
            SetAside = FirstNonBlank(
                ReadString(fields, "setasidedescription", "set_aside_description"),
                ReadString(fields, "typeofsetasidedescription", "type_of_set_aside_description"),
                ReadString(fields, "typeofsetaside", "type_of_set_aside", "setaside", "set_aside")),
            Summary = ReadString(fields, "summary"),
            Overview = ReadString(fields, "overview"),
            Description = ReadString(fields, "description"),
            Assignee = assignee,
            Outcome = outcome,
            CreatedAt = ReadString(fields, "pursuitcreatedat", "pursuit_created_at", "createdat", "created_at"),
            LastActivityAt = lastActivity,
            LastActivityAvailable = lastActivity is not null,
            CleatusUrl = cleatusUrl,
            SourceUrl = ReadString(fields, "sourceurl", "source_url", "providerurl", "provider_url"),
        };
    }

    private static Dictionary<string, JsonElement> FlattenPursuit(JsonElement root)
    {
        var map = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        if (root.ValueKind != JsonValueKind.Object)
        {
            return map;
        }

        // GET /v1/pursuits/{id} envelope: { pursuit, contract_summary, recent_activity, view_url }
        if (TryGetIgnoreCase(root, "pursuit", out var wrapped)
            && wrapped.ValueKind == JsonValueKind.Object)
        {
            map = FlattenPursuit(wrapped);
            if (TryGetIgnoreCase(root, "contract_summary", out var summary)
                && summary.ValueKind == JsonValueKind.Object)
            {
                MergeNestedContract(map, summary);
            }

            Restore(map, IndexObject(wrapped),
                "id", "title", "phase", "status", "archived", "favorite");
            Restore(map, IndexObject(root),
                "viewurl", "view_url",
                "pursuitviewurl", "pursuit_view_url",
                "recentactivity", "recent_activity");
            return map;
        }

        if (TryGetIgnoreCase(root, "data", out var data)
            && data.ValueKind == JsonValueKind.Object
            && !HasLikelyOpportunityFields(root)
            && !TryGetIgnoreCase(root, "phase", out _)
            && !TryGetIgnoreCase(root, "outcome", out _))
        {
            return FlattenPursuit(data);
        }

        Merge(map, IndexObject(root));

        foreach (var nestedName in new[] { "contract", "opportunity", "contract_summary" })
        {
            if (TryGetIgnoreCase(root, nestedName, out var nested) && nested.ValueKind == JsonValueKind.Object)
            {
                MergeNestedContract(map, nested);
            }
        }

        Restore(map, IndexObject(root),
            "id", "pursuitid", "pursuit_id",
            "phase", "status", "outcome",
            "columntitle", "column_title", "columnid", "column_id",
            "archived", "favorite",
            "pursuittitle", "pursuit_title",
            "createdat", "created_at", "pursuitcreatedat", "pursuit_created_at",
            "updatedat", "updated_at", "lastactivity", "last_activity",
            "viewurl", "view_url", "pursuitviewurl", "pursuit_view_url",
            "recentactivity", "recent_activity");

        return map;
    }

    private static void MergeNestedContract(Dictionary<string, JsonElement> map, JsonElement nested)
    {
        var nestedMap = IndexObject(nested);
        if (nestedMap.TryGetValue("id", out var nestedId) || nestedMap.TryGetValue("Id", out nestedId))
        {
            map["contractid"] = nestedId;
            map["contract_id"] = nestedId;
            map["opportunityid"] = nestedId;
            map["opportunity_id"] = nestedId;
        }

        foreach (var pair in nestedMap)
        {
            if (string.Equals(Normalize(pair.Key), "id", StringComparison.Ordinal))
            {
                continue;
            }

            map[pair.Key] = pair.Value;
        }
    }

    private static string? ReadAssignee(Dictionary<string, JsonElement> fields)
    {
        var direct = ReadString(
            fields,
            "assignee",
            "assigneename",
            "assignee_name",
            "assignedto",
            "assigned_to",
            "owner",
            "ownername",
            "owner_name",
            "owneremail",
            "owner_email");
        if (!string.IsNullOrWhiteSpace(direct))
        {
            return direct;
        }

        foreach (var name in new[] { "assignees", "assignedto", "assigned_to", "owners" })
        {
            if (!(fields.TryGetValue(name, out var value) || fields.TryGetValue(Normalize(name), out value)))
            {
                continue;
            }

            if (value.ValueKind == JsonValueKind.Array)
            {
                var parts = value.EnumerateArray()
                    .Select(item => item.ValueKind == JsonValueKind.Object
                        ? StringifyNameObject(item)
                        : Stringify(item))
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .ToArray();
                if (parts.Length > 0)
                {
                    return string.Join(", ", parts);
                }
            }
            else if (value.ValueKind == JsonValueKind.Object)
            {
                var nested = StringifyNameObject(value);
                if (!string.IsNullOrWhiteSpace(nested))
                {
                    return nested;
                }
            }
        }

        return null;
    }

    private static string? StringifyNameObject(JsonElement obj)
    {
        var fields = IndexObject(obj);
        return FirstNonBlank(
            ReadString(fields, "fullname", "full_name", "name", "email", "label", "title"));
    }

    private static string? ReadLatestActivity(Dictionary<string, JsonElement> fields)
    {
        if (!(fields.TryGetValue("recent_activity", out var value)
            || fields.TryGetValue("recentactivity", out value)
            || fields.TryGetValue(Normalize("recent_activity"), out value)))
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        DateTimeOffset? latest = null;
        string? latestRaw = null;
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var nested = IndexObject(item);
            var raw = ReadString(nested, "createdat", "created_at");
            if (raw is null || !DateTimeOffset.TryParse(raw, out var parsed))
            {
                continue;
            }

            if (latest is null || parsed > latest)
            {
                latest = parsed;
                latestRaw = raw;
            }
        }

        return latestRaw;
    }

    private static IEnumerable<JsonElement> EnumerateItems(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in root.EnumerateArray())
            {
                yield return item;
            }

            yield break;
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            yield break;
        }

        foreach (var name in new[] { "results", "items", "recommendations", "opportunities", "pursuits", "pipeline", "data" })
        {
            if (TryGetIgnoreCase(root, name, out var candidate) && candidate.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in candidate.EnumerateArray())
                {
                    yield return item;
                }

                yield break;
            }
        }

        if (TryGetIgnoreCase(root, "data", out var data) && data.ValueKind == JsonValueKind.Object)
        {
            foreach (var item in EnumerateItems(data))
            {
                yield return item;
            }

            yield break;
        }

        yield return root;
    }

    private static Dictionary<string, JsonElement> FlattenOpportunity(JsonElement root)
    {
        var map = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        if (root.ValueKind != JsonValueKind.Object)
        {
            return map;
        }

        if (TryGetIgnoreCase(root, "data", out var data)
            && data.ValueKind == JsonValueKind.Object
            && !HasLikelyOpportunityFields(root))
        {
            return FlattenOpportunity(data);
        }

        Merge(map, IndexObject(root));

        foreach (var nestedName in new[] { "contract", "opportunity" })
        {
            if (TryGetIgnoreCase(root, nestedName, out var nested) && nested.ValueKind == JsonValueKind.Object)
            {
                Merge(map, IndexObject(nested));
            }
        }

        Restore(map, IndexObject(root),
            "id",
            "matchscore", "match_score", "score",
            "matchreason", "match_reason",
            "recommendationreason", "recommendation_reason",
            "inpipeline", "in_pipeline",
            "viewurl", "view_url",
            "pursuitviewurl", "pursuit_view_url");

        return map;
    }

    private static bool HasLikelyOpportunityFields(JsonElement obj) =>
        TryGetIgnoreCase(obj, "title", out _)
        || TryGetIgnoreCase(obj, "contract", out _)
        || TryGetIgnoreCase(obj, "opportunity", out _)
        || TryGetIgnoreCase(obj, "agencyName", out _)
        || TryGetIgnoreCase(obj, "agency_name", out _)
        || TryGetIgnoreCase(obj, "agency", out _)
        || TryGetIgnoreCase(obj, "view_url", out _);

    private static void Restore(
        Dictionary<string, JsonElement> target,
        Dictionary<string, JsonElement> parent,
        params string[] names)
    {
        foreach (var name in names)
        {
            if (parent.TryGetValue(name, out var value) || parent.TryGetValue(Normalize(name), out value))
            {
                target[name] = value;
                target[Normalize(name)] = value;
            }
        }
    }

    private static Dictionary<string, JsonElement> IndexObject(JsonElement obj)
    {
        var map = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return map;
        }

        foreach (var property in obj.EnumerateObject())
        {
            map[property.Name] = property.Value;
            map[Normalize(property.Name)] = property.Value;
        }

        return map;
    }

    private static void Merge(Dictionary<string, JsonElement> target, Dictionary<string, JsonElement> source)
    {
        foreach (var pair in source)
        {
            target[pair.Key] = pair.Value;
        }
    }

    private static string Normalize(string name) =>
        name.Replace("_", string.Empty, StringComparison.Ordinal).ToLowerInvariant();

    private static bool TryGetIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        foreach (var property in obj.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string? ReadString(Dictionary<string, JsonElement> fields, params string[] names)
    {
        foreach (var name in names)
        {
            if (fields.TryGetValue(name, out var value) || fields.TryGetValue(Normalize(name), out value))
            {
                var text = Stringify(value);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    return text.Trim();
                }
            }
        }

        return null;
    }

    private static bool? ReadBool(Dictionary<string, JsonElement> fields, params string[] names)
    {
        foreach (var name in names)
        {
            if (!(fields.TryGetValue(name, out var value) || fields.TryGetValue(Normalize(name), out value)))
            {
                continue;
            }

            switch (value.ValueKind)
            {
                case JsonValueKind.True:
                    return true;
                case JsonValueKind.False:
                    return false;
                case JsonValueKind.String when bool.TryParse(value.GetString(), out var parsed):
                    return parsed;
                case JsonValueKind.Number when value.TryGetInt32(out var number):
                    return number != 0;
            }
        }

        return null;
    }

    private static double? ReadScore(Dictionary<string, JsonElement> fields)
    {
        foreach (var name in new[] { "matchscore", "match_score", "matchquality", "match_quality", "score" })
        {
            var number = ReadNumber(fields, name);
            if (number is not null)
            {
                return number;
            }
        }

        return null;
    }

    private static double? ReadNumber(Dictionary<string, JsonElement> fields, string name)
    {
        if (!(fields.TryGetValue(name, out var value) || fields.TryGetValue(Normalize(name), out value)))
        {
            return null;
        }

        switch (value.ValueKind)
        {
            case JsonValueKind.Number when value.TryGetDouble(out var number):
                return number;
            case JsonValueKind.String when double.TryParse(
                value.GetString(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var parsed):
                return parsed;
            default:
                return null;
        }
    }

    private static string? ReadNaics(Dictionary<string, JsonElement> fields)
    {
        var single = ReadString(fields, "naicsid", "naics_id", "naics", "naicscode", "naics_code");
        if (!string.IsNullOrWhiteSpace(single))
        {
            return single;
        }

        foreach (var name in new[] { "naicscodes", "naics_codes" })
        {
            if (!(fields.TryGetValue(name, out var value) || fields.TryGetValue(Normalize(name), out value)))
            {
                continue;
            }

            if (value.ValueKind == JsonValueKind.Array)
            {
                var parts = value.EnumerateArray()
                    .Select(Stringify)
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .ToArray();
                if (parts.Length > 0)
                {
                    return string.Join(", ", parts);
                }
            }
        }

        return null;
    }

    private static string? ReadPlace(Dictionary<string, JsonElement> fields)
    {
        var direct = ReadString(fields, "placeofperformance", "place_of_performance");
        if (!string.IsNullOrWhiteSpace(direct))
        {
            return direct;
        }

        var city = ReadString(fields, "placeofperformancecityname", "place_of_performance_city_name", "officecity", "office_city");
        var state = ReadString(
            fields,
            "placeofperformancecitystatename",
            "place_of_performance_city_state_name",
            "placeofperformancecitystatecode",
            "place_of_performance_city_state_code",
            "officestate",
            "office_state");
        var zip = ReadString(fields, "placeofperformancezipcode", "place_of_performance_zipcode", "officezipcode", "office_zipcode");

        var parts = new[] { city, state, zip }.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
        return parts.Length == 0 ? null : string.Join(", ", parts);
    }

    private static string ResolveCleatusUrl(
        Dictionary<string, JsonElement> fields,
        string id,
        string appBaseUrl,
        bool pursuitFallback)
    {
        foreach (var name in new[]
        {
            "viewurl", "view_url",
            "pursuitviewurl", "pursuit_view_url",
            "cleatusurl", "cleatus_url",
            "weburl", "web_url",
            "permalink", "url", "href",
        })
        {
            var candidate = ReadString(fields, name);
            if (!string.IsNullOrWhiteSpace(candidate) &&
                Uri.TryCreate(candidate, UriKind.Absolute, out var uri) &&
                uri.Host.Contains("cleat.ai", StringComparison.OrdinalIgnoreCase))
            {
                return candidate;
            }
        }

        return pursuitFallback ? BuildCleatusPursuitUrl(id, appBaseUrl) : BuildCleatusUrl(id, appBaseUrl);
    }

    private static string? Stringify(JsonElement value) =>
        value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.ToString(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null,
        };

    private static string? FirstNonBlank(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    private static string? ReadFilterValue(Dictionary<string, JsonElement> fields, params string[] names)
    {
        foreach (var name in names)
        {
            if (!(fields.TryGetValue(name, out var value) || fields.TryGetValue(Normalize(name), out value)))
            {
                continue;
            }

            if (value.ValueKind == JsonValueKind.Array)
            {
                var parts = value.EnumerateArray()
                    .Select(Stringify)
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .ToArray();
                if (parts.Length > 0)
                {
                    return string.Join(",", parts);
                }

                continue;
            }

            var text = Stringify(value);
            if (!string.IsNullOrWhiteSpace(text))
            {
                return text.Trim();
            }
        }

        return null;
    }
}
