using System.Text.Json;
using Intranet.Api.Cleat;
using Xunit;

namespace Intranet.Api.Tests;

public class CleatJsonMapperTests
{
    [Fact]
    public void MapsOpenApiRecommendationResultsWithViewUrlAndReason()
    {
        var json = """
            {
              "count_only": false,
              "results": [
                {
                  "id": "contract_abc",
                  "title": "Environmental sampling",
                  "agency": "U.S. Army Corps of Engineers",
                  "naics": "541620",
                  "posted_date": "2026-08-01T00:00:00Z",
                  "deadline_date": "2026-09-15T21:00:00Z",
                  "solicitation_number": "W912P626R0001",
                  "set_aside": "Total Small Business",
                  "summary": "Lab analysis support",
                  "match_score": 91.5,
                  "recommendation_reason": "NAICS and past performance align",
                  "in_pipeline": false,
                  "place_of_performance": "Vicksburg, MS",
                  "view_url": "https://www.cleat.ai/app/contracts/contract_abc",
                  "pursuit_view_url": "https://www.cleat.ai/app/pipeline/pur_from_rec"
                }
              ],
              "has_more": true,
              "cursor": "cur_2"
            }
            """;

        var mapped = CleatJsonMapper.MapRecommendations(Parse(json), "https://www.cleat.ai");

        Assert.True(mapped.HasMore);
        Assert.Equal("cur_2", mapped.NextCursor);
        var item = Assert.Single(mapped.Items);
        Assert.Equal("contract_abc", item.Id);
        Assert.Equal("Environmental sampling", item.Title);
        Assert.Equal("U.S. Army Corps of Engineers", item.Agency);
        Assert.Equal("541620", item.Naics);
        Assert.Equal(91.5, item.Score);
        Assert.Equal("W912P626R0001", item.SolicitationNumber);
        Assert.Equal("Total Small Business", item.SetAside);
        Assert.Equal("Lab analysis support", item.Summary);
        Assert.False(item.InPipeline);
        Assert.Equal("NAICS and past performance align", item.MatchReason);
        Assert.Equal("Vicksburg, MS", item.PlaceOfPerformance);
        Assert.Equal("https://www.cleat.ai/app/contracts/contract_abc", item.CleatusUrl);
    }

    [Fact]
    public void PrefersViewUrlOverHandBuiltFallback()
    {
        var mapped = CleatJsonMapper.TryMapOpportunity(
            Parse("""
                {
                  "id": "contract_nested",
                  "title": "Nested",
                  "match_score": 88,
                  "view_url": "https://www.cleat.ai/app/contracts/contract_nested"
                }
                """),
            "https://www.cleat.ai");
        Assert.NotNull(mapped);
        Assert.Equal("contract_nested", mapped.Id);
        Assert.Equal("Nested", mapped.Title);
        Assert.Equal(88, mapped.Score);
        Assert.Equal("https://www.cleat.ai/app/contracts/contract_nested", mapped.CleatusUrl);
    }

    [Fact]
    public void MapsCamelCaseFlatOpportunity()
    {
        var json = """
            {
              "id": "forecast_9",
              "title": "Lab hood recertification",
              "agencyName": "EPA",
              "naicsId": "541380",
              "matchScore": 80,
              "postedDate": "2026-07-04",
              "deadlineDate": "2026-08-20",
              "solicitationNumber": "68HERH26R0002",
              "typeOfSetAside": "WOSB",
              "cleatusUrl": "https://www.cleat.ai/dashboard/contracts/forecast_9"
            }
            """;

        var mapped = CleatJsonMapper.TryMapOpportunity(Parse(json), "https://example.invalid");
        Assert.NotNull(mapped);
        Assert.Equal("Lab hood recertification", mapped.Title);
        Assert.Equal("EPA", mapped.Agency);
        Assert.Equal(80, mapped.Score);
        Assert.Equal("WOSB", mapped.SetAside);
        Assert.Equal("https://www.cleat.ai/dashboard/contracts/forecast_9", mapped.CleatusUrl);
    }

    [Fact]
    public void FallsBackToHandBuiltUrlWhenViewUrlMissing()
    {
        var mapped = CleatJsonMapper.TryMapOpportunity(
            Parse("""{ "id": "contract_min" }"""),
            "https://www.cleat.ai");
        Assert.NotNull(mapped);
        Assert.Null(mapped.Title);
        Assert.Null(mapped.Agency);
        Assert.Null(mapped.Score);
        Assert.Equal("https://www.cleat.ai/dashboard/contracts/contract_min", mapped.CleatusUrl);
    }

    [Fact]
    public void SkipsItemsWithoutIdAndDoesNotThrowOnUnknownFields()
    {
        var json = """
            {
              "results": [
                { "title": "no id here", "extra": { "nested": true } },
                { "id": "contract_ok", "title": "Keep me", "unexpectedArray": [1, 2, 3] }
              ]
            }
            """;

        var mapped = CleatJsonMapper.MapRecommendations(Parse(json), "https://www.cleat.ai");
        var item = Assert.Single(mapped.Items);
        Assert.Equal("contract_ok", item.Id);
        Assert.Equal("Keep me", item.Title);
    }

    [Fact]
    public void RootArrayIsAccepted()
    {
        var json = """
            [
              { "id": "contract_a", "title": "A" },
              { "id": "contract_b", "title": "B" }
            ]
            """;

        var mapped = CleatJsonMapper.MapRecommendations(Parse(json), "https://www.cleat.ai");
        Assert.Equal(2, mapped.Items.Count);
        Assert.False(mapped.HasMore);
    }

    [Fact]
    public void IgnoresNonCleatusUrlFieldsWhenBuildingDeepLink()
    {
        var json = """
            { "id": "contract_x", "url": "https://sam.gov/not-cleatus", "sourceUrl": "https://sam.gov/opp/1" }
            """;
        var mapped = CleatJsonMapper.TryMapOpportunity(Parse(json), "https://www.cleat.ai");
        Assert.NotNull(mapped);
        Assert.Equal("https://www.cleat.ai/dashboard/contracts/contract_x", mapped.CleatusUrl);
        Assert.Equal("https://sam.gov/opp/1", mapped.SourceUrl);
    }

    [Fact]
    public void MapsPursuitEnvelopeWithRecentActivityAndViewUrl()
    {
        var json = """
            {
              "pursuit": {
                "id": "pur_abc",
                "title": "Lab sampling IDIQ",
                "phase": "preparing",
                "archived": false
              },
              "contract_summary": {
                "id": "contract_xyz",
                "title": "Nested title",
                "agency": "EPA",
                "deadline_date": "2026-09-01T00:00:00Z"
              },
              "recent_activity": [
                { "id": "act_1", "created_at": "2026-07-01T00:00:00Z" },
                { "id": "act_2", "created_at": "2026-08-20T12:00:00Z" }
              ],
              "view_url": "https://www.cleat.ai/app/pipeline/pur_abc"
            }
            """;

        var mapped = CleatJsonMapper.TryMapPursuit(Parse(json), "https://www.cleat.ai");
        Assert.NotNull(mapped);
        Assert.Equal("pur_abc", mapped.Id);
        Assert.Equal("contract_xyz", mapped.OpportunityId);
        Assert.Equal("Lab sampling IDIQ", mapped.Title);
        Assert.Equal("EPA", mapped.Agency);
        Assert.Equal("preparing", mapped.Phase);
        Assert.Equal("2026-09-01T00:00:00Z", mapped.DeadlineDate);
        Assert.True(mapped.LastActivityAvailable);
        Assert.Equal("2026-08-20T12:00:00Z", mapped.LastActivityAt);
        Assert.Equal("https://www.cleat.ai/app/pipeline/pur_abc", mapped.CleatusUrl);
    }

    [Fact]
    public void MapsPipelineSearchOutcomeAndViewUrl()
    {
        var json = """
            {
              "count_only": false,
              "results": [
                {
                  "id": "pur_win",
                  "contract_id": "contract_1",
                  "title": "Won lab work",
                  "phase": null,
                  "outcome": "won",
                  "tags": [],
                  "due_date": "2026-10-01T00:00:00Z",
                  "match_score": 70,
                  "archived": false,
                  "view_url": "https://www.cleat.ai/app/pipeline/pur_win"
                }
              ],
              "has_more": false,
              "cursor": null
            }
            """;

        var mapped = CleatJsonMapper.MapPipelineSearch(Parse(json), "https://www.cleat.ai");
        var item = Assert.Single(mapped.Items);
        Assert.Equal("pur_win", item.Id);
        Assert.Equal("contract_1", item.OpportunityId);
        Assert.Equal("won", item.Outcome);
        Assert.Equal("2026-10-01T00:00:00Z", item.DeadlineDate);
        Assert.Equal("https://www.cleat.ai/app/pipeline/pur_win", item.CleatusUrl);
        Assert.True(PipelineCloseoutRules.IsClosed(item));
    }

    [Fact]
    public void MapsPipelineColumnsByTitle()
    {
        var json = """
            {
              "columns": [
                { "id": "col_won", "title": "Won", "position": 4 },
                { "id": "col_lost", "title": "lost", "position": 5 }
              ]
            }
            """;
        var columns = CleatJsonMapper.MapPipelineColumns(Parse(json));
        Assert.Equal(2, columns.Count);
        Assert.Equal("col_won", columns[0].Id);
        Assert.Equal("Won", columns[0].Title);
        Assert.Equal("col_lost", columns[1].Id);
    }

    [Fact]
    public void MapsSkillsListCategoriesAndPromptText()
    {
        var json = """
            {
              "categories": [
                { "id": "cat_capture", "name": "Capture" }
              ],
              "results": [
                {
                  "id": "skill_abc",
                  "title": "NAICS capture",
                  "prompt_text": "Prefer 541620",
                  "category_id": "cat_capture",
                  "is_shared": true,
                  "is_favorite": false,
                  "is_owned_by_me": true,
                  "view_url": "https://www.cleat.ai/app/skills/skill_abc"
                }
              ],
              "has_more": true,
              "cursor": "skill_cur"
            }
            """;

        var mapped = CleatJsonMapper.MapSkills(Parse(json));
        Assert.True(mapped.HasMore);
        Assert.Equal("skill_cur", mapped.NextCursor);
        var category = Assert.Single(mapped.Categories);
        Assert.Equal("cat_capture", category.Id);
        Assert.Equal("Capture", category.Name);
        var skill = Assert.Single(mapped.Items);
        Assert.Equal("skill_abc", skill.Id);
        Assert.Equal("NAICS capture", skill.Title);
        Assert.Equal("Prefer 541620", skill.PromptText);
        Assert.Equal("cat_capture", skill.CategoryId);
        Assert.True(skill.IsShared);
        Assert.True(skill.IsOwnedByMe);
        Assert.Equal("https://www.cleat.ai/app/skills/skill_abc", skill.CleatusUrl);
    }

    [Fact]
    public void MapsWrappedSkillCreateResponse()
    {
        var mapped = CleatJsonMapper.TryMapSkill(Parse("""
            {
              "skill": {
                "id": "skill_new",
                "title": "Shared prompt",
                "prompt_text": "Look for lab work",
                "is_shared": true,
                "is_owned_by_me": true
              },
              "already_saved": false
            }
            """));
        Assert.NotNull(mapped);
        Assert.Equal("skill_new", mapped.Id);
        Assert.Equal("Shared prompt", mapped.Title);
        Assert.Equal("Look for lab work", mapped.PromptText);
        Assert.True(mapped.IsShared);
        Assert.True(mapped.IsOwnedByMe);
    }

    [Fact]
    public void MapsSavedSearchesFiltersAndNotifications()
    {
        var json = """
            {
              "results": [
                {
                  "id": "ss_1",
                  "name": "Army lab",
                  "filters": {
                    "query": "sampling",
                    "naics_codes": ["541620", "541330"],
                    "notice_type": "solicitation",
                    "states": "MS,LA",
                    "contract_sources": "sam"
                  },
                  "notifications_enabled": true,
                  "delivery_cadence": "daily",
                  "view_url": "https://www.cleat.ai/app/saved-searches/ss_1"
                }
              ],
              "has_more": false
            }
            """;

        var mapped = CleatJsonMapper.MapSavedSearches(Parse(json));
        var item = Assert.Single(mapped.Items);
        Assert.Equal("ss_1", item.Id);
        Assert.Equal("Army lab", item.Name);
        Assert.Equal("sampling", item.Filters.Query);
        Assert.Equal("541620,541330", item.Filters.NaicsCodes);
        Assert.Equal("solicitation", item.Filters.NoticeTypes);
        Assert.Equal("MS,LA", item.Filters.States);
        Assert.Equal("sam", item.Filters.ContractSources);
        Assert.True(item.NotificationsEnabled);
        Assert.Equal("daily", item.DeliveryCadence);
        Assert.Equal("https://www.cleat.ai/app/saved-searches/ss_1", item.CleatusUrl);
    }

    [Fact]
    public void MapsWrappedSavedSearchCreateResponse()
    {
        var mapped = CleatJsonMapper.TryMapSavedSearch(Parse("""
            {
              "saved_search": {
                "id": "ss_new",
                "name": "Quiet search",
                "filters": { "query": "lead" },
                "notifications_enabled": false
              }
            }
            """));
        Assert.NotNull(mapped);
        Assert.Equal("ss_new", mapped.Id);
        Assert.Equal("Quiet search", mapped.Name);
        Assert.Equal("lead", mapped.Filters.Query);
        Assert.False(mapped.NotificationsEnabled);
    }

    [Fact]
    public void MapsOpportunitySearchTheSameAsRecommendations()
    {
        var json = """
            {
              "results": [
                {
                  "id": "contract_search",
                  "title": "Search hit",
                  "match_score": 77,
                  "view_url": "https://www.cleat.ai/app/contracts/contract_search"
                }
              ],
              "has_more": false
            }
            """;
        var mapped = CleatJsonMapper.MapOpportunitySearch(Parse(json), "https://www.cleat.ai");
        var item = Assert.Single(mapped.Items);
        Assert.Equal("contract_search", item.Id);
        Assert.Equal("Search hit", item.Title);
        Assert.Equal(77, item.Score);
        Assert.Equal("https://www.cleat.ai/app/contracts/contract_search", item.CleatusUrl);
    }

    [Fact]
    public void MapsApiKeyExpiryWithinThirtyDays()
    {
        var expires = DateTimeOffset.Parse("2026-12-20T00:00:00Z");
        var json = $$"""
            {
              "apiKeys": [
                { "id": "key_1", "name": "intranet", "expiresAt": "{{expires:O}}" }
              ]
            }
            """;
        var status = CleatJsonMapper.MapApiKeyStatus(
            Parse(json),
            DateTimeOffset.Parse("2026-12-10T00:00:00Z"));
        Assert.True(status.ExpiryAvailable);
        Assert.False(status.Expired);
        Assert.True(status.WarnWithin30Days);
        Assert.Equal(10, status.DaysUntilExpiry);
    }

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();
}
