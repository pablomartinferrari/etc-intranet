namespace Intranet.Api.Cleat;

/// <summary>
/// Sales access. <see cref="EnforceRoles"/> stays false until Entra app roles
/// Sales.Read and Sales.Write are assigned, so signed-in staff keep current access.
/// </summary>
public sealed class SalesOptions
{
    public const string SectionName = "Sales";

    /// <summary>
    /// When false (default), any authenticated user may read and write Sales/CLEATUS.
    /// When true, reads need Sales.Read or Sales.Write; close-out and other writes need Sales.Write.
    /// </summary>
    public bool EnforceRoles { get; set; }

    public SalesTestBenchOptions TestBench { get; set; } = new();
}

/// <summary>
/// Prompt test bench. Off by default until AI spend is approved.
/// Bind as <c>Sales__TestBench__Enabled</c> / <c>Sales__TestBench__WorkflowsEnabled</c>.
/// </summary>
public sealed class SalesTestBenchOptions
{
    public bool Enabled { get; set; }

    /// <summary>Optional CLEATUS workflow runs that spend credits. Default off.</summary>
    public bool WorkflowsEnabled { get; set; }

    public int DefaultVariationCount { get; set; } = 3;

    public int MaxVariationCount { get; set; } = 5;
}
