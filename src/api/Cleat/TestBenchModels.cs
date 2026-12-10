namespace Intranet.Api.Cleat;

public sealed class TestBenchConfigDto
{
    public bool Enabled { get; init; }
    public bool WorkflowsEnabled { get; init; }
    public int DefaultVariationCount { get; init; }
    public int MaxVariationCount { get; init; }
    public bool CanCreateSavedSearch { get; init; }
    public IReadOnlyList<string> NoticeTypes { get; init; } = TestBenchFilterParser.NoticeTypes;
}

public sealed class TestBenchProposeRequest
{
    public string? RequestText { get; init; }
    public int? Count { get; init; }
}

public sealed class TestBenchProposeResponse
{
    public required string RequestText { get; init; }
    public required IReadOnlyList<TestBenchVariationDto> Variations { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public string? Provider { get; init; }
    public string? Model { get; init; }
}

public sealed class TestBenchVariationDto
{
    public required string Label { get; init; }
    public string? Rationale { get; init; }
    public required TestBenchFilterDto Filters { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

public sealed class TestBenchFilterDto
{
    public string? Query { get; init; }
    public string? NaicsCodes { get; init; }
    public string? Agencies { get; init; }
    public string? States { get; init; }
    public string? SetAsides { get; init; }
    public string? NoticeType { get; init; }
    public string? PostedSince { get; init; }
    public string? DueBefore { get; init; }
    public double? MinScore { get; init; }
    public string? Status { get; init; }
}

public sealed class TestBenchRunRequest
{
    public string? RequestText { get; init; }
    public IReadOnlyList<TestBenchVariationDto>? Variations { get; init; }
}

public sealed class TestBenchRunResponse
{
    public long RunId { get; init; }
    public required IReadOnlyList<TestBenchVariationResultDto> Variations { get; init; }
    public required int[][] Overlap { get; init; }
    public required IReadOnlyList<TestBenchCombinedHitDto> Combined { get; init; }
    public int CombinedCount { get; init; }
}

public sealed class TestBenchVariationResultDto
{
    public required string Label { get; init; }
    public string? Rationale { get; init; }
    public required TestBenchFilterDto Filters { get; init; }
    public int Count { get; init; }
    public double? AvgScore { get; init; }
    public double? MedianScore { get; init; }
    public IReadOnlyList<string> UniqueIds { get; init; } = [];
    public required IReadOnlyList<OpportunityDto> Items { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

public sealed class TestBenchCombinedHitDto
{
    public required OpportunityDto Opportunity { get; init; }
    public required IReadOnlyList<int> VariationIndexes { get; init; }
    public required IReadOnlyList<string> VariationLabels { get; init; }
}

public sealed class WorkflowListDto
{
    public required IReadOnlyList<TestBenchWorkflowDto> Items { get; init; }
    public bool HasMore { get; init; }
    public string? NextCursor { get; init; }
}

public sealed class TestBenchWorkflowDto
{
    public required string Id { get; init; }
    public string? Name { get; init; }
    public string? Status { get; init; }
    public string? TriggerEvent { get; init; }
    public string? CleatusUrl { get; init; }
}

public sealed class TestBenchCreditDto
{
    public double UsedCredits { get; init; }
    public double TotalCredits { get; init; }
    public double RemainingCredits { get; init; }
    public bool IsOverLimit { get; init; }
    public bool EnforcementEnabled { get; init; }
}

public sealed class TestBenchWorkflowRunDto
{
    public required string Id { get; init; }
    public string? WorkflowId { get; init; }
    public required string Status { get; init; }
    public string? Error { get; init; }
    public string? CleatusUrl { get; init; }
    public string? StartedAt { get; init; }
    public string? CompletedAt { get; init; }
}

public sealed class TestBenchWorkflowRunRequest
{
    public string? OpportunityId { get; init; }
    public bool Confirm { get; init; }
}

public sealed class TestBenchDisabledException : Exception
{
    public TestBenchDisabledException()
        : base("The Sales test bench is not enabled.")
    {
    }
}

public sealed class TestBenchWorkflowsDisabledException : Exception
{
    public TestBenchWorkflowsDisabledException()
        : base("CLEATUS workflow runs are not enabled.")
    {
    }
}
