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
}
