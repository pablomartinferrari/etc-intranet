namespace Intranet.Api.Cleat;

public static class TestBenchOverlap
{
    public static TestBenchRunResponse Build(
        IReadOnlyList<TestBenchVariationDto> variations,
        IReadOnlyList<IReadOnlyList<OpportunityDto>> pages)
    {
        var results = new List<TestBenchVariationResultDto>(variations.Count);
        var idSets = new List<HashSet<string>>(variations.Count);
        for (var i = 0; i < variations.Count; i++)
        {
            var items = i < pages.Count ? pages[i] : [];
            var scores = items.Select(item => item.Score).Where(score => score is not null).Select(score => score!.Value).OrderBy(v => v).ToList();
            var ids = new HashSet<string>(items.Select(item => item.Id), StringComparer.OrdinalIgnoreCase);
            idSets.Add(ids);
            results.Add(new TestBenchVariationResultDto
            {
                Label = variations[i].Label,
                Rationale = variations[i].Rationale,
                Filters = variations[i].Filters,
                Warnings = variations[i].Warnings,
                Count = items.Count,
                AvgScore = scores.Count == 0 ? null : Math.Round(scores.Average(), 2),
                MedianScore = Median(scores),
                UniqueIds = [],
                Items = items.ToArray(),
            });
        }

        var overlap = new int[variations.Count][];
        for (var i = 0; i < variations.Count; i++)
        {
            overlap[i] = new int[variations.Count];
            for (var j = 0; j < variations.Count; j++)
            {
                overlap[i][j] = idSets[i].Count(id => idSets[j].Contains(id));
            }
        }

        var unique = new List<string>[variations.Count];
        for (var i = 0; i < variations.Count; i++)
        {
            unique[i] = idSets[i]
                .Where(id => !idSets.Where((_, index) => index != i).Any(other => other.Contains(id)))
                .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        results = results
            .Select((row, index) => new TestBenchVariationResultDto
            {
                Label = row.Label,
                Rationale = row.Rationale,
                Filters = row.Filters,
                Warnings = row.Warnings,
                Count = row.Count,
                AvgScore = row.AvgScore,
                MedianScore = row.MedianScore,
                UniqueIds = unique[index],
                Items = row.Items,
            })
            .ToList();

        var combinedMap = new Dictionary<string, (OpportunityDto Opportunity, List<int> Indexes)>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < results.Count; i++)
        {
            foreach (var item in results[i].Items)
            {
                if (combinedMap.TryGetValue(item.Id, out var existing))
                {
                    existing.Indexes.Add(i);
                }
                else
                {
                    combinedMap[item.Id] = (item, [i]);
                }
            }
        }

        var combined = combinedMap.Values
            .OrderByDescending(row => row.Opportunity.Score ?? 0)
            .ThenBy(row => row.Opportunity.Title ?? row.Opportunity.Id, StringComparer.OrdinalIgnoreCase)
            .Select(row => new TestBenchCombinedHitDto
            {
                Opportunity = row.Opportunity,
                VariationIndexes = row.Indexes,
                VariationLabels = row.Indexes.Select(index => results[index].Label).ToArray(),
            })
            .ToList();

        return new TestBenchRunResponse
        {
            Variations = results,
            Overlap = overlap,
            Combined = combined,
            CombinedCount = combined.Count,
        };
    }

    public static double? Median(IReadOnlyList<double> sorted)
    {
        if (sorted.Count == 0)
        {
            return null;
        }

        var mid = sorted.Count / 2;
        if (sorted.Count % 2 == 1)
        {
            return Math.Round(sorted[mid], 2);
        }

        return Math.Round((sorted[mid - 1] + sorted[mid]) / 2.0, 2);
    }
}
