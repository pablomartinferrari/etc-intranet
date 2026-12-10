using System.Security.Claims;
using Intranet.Api.FeatureRequests;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace Intranet.Api.Cleat;

public static class SalesRoles
{
    public const string Read = "Sales.Read";
    public const string Write = "Sales.Write";

    public const string PolicyRead = "SalesRead";
    public const string PolicyWrite = "SalesWrite";
}

public sealed class SalesAccessRequirement(bool write) : IAuthorizationRequirement
{
    public bool Write { get; } = write;
}

public sealed class SalesAccessHandler(IOptions<SalesOptions> options)
    : AuthorizationHandler<SalesAccessRequirement>
{
    private readonly SalesOptions _options = options.Value;

    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        SalesAccessRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            return Task.CompletedTask;
        }

        if (!_options.EnforceRoles || Meets(context.User, requirement.Write))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }

    public static bool Meets(ClaimsPrincipal user, bool write)
    {
        if (write)
        {
            return HasRole(user, SalesRoles.Write);
        }

        return HasRole(user, SalesRoles.Read) || HasRole(user, SalesRoles.Write);
    }

    public static bool HasRole(ClaimsPrincipal user, string role)
    {
        if (user.IsInRole(role))
        {
            return true;
        }

        return user.Claims.Any(claim =>
            (claim.Type is ClaimTypes.Role or "roles" or "role")
            && string.Equals(claim.Value, role, StringComparison.OrdinalIgnoreCase));
    }
}

public static class PromptLibraryAccess
{
    public static bool CanCreate(SalesOptions options, ClaimsPrincipal user)
    {
        if (user.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        if (!options.EnforceRoles)
        {
            return true;
        }

        return SalesAccessHandler.HasRole(user, SalesRoles.Write);
    }

    public static bool CanEdit(
        SalesOptions options,
        ClaimsPrincipal user,
        string? ownerUserId,
        bool ownedByMe = false)
    {
        if (user.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        if (!options.EnforceRoles)
        {
            return true;
        }

        if (SalesAccessHandler.HasRole(user, SalesRoles.Write))
        {
            return true;
        }

        if (ownedByMe)
        {
            return true;
        }

        var actor = FeatureRequestActor.FromUser(user);
        return !string.IsNullOrWhiteSpace(ownerUserId)
            && !string.IsNullOrWhiteSpace(actor.ObjectId)
            && string.Equals(ownerUserId, actor.ObjectId, StringComparison.OrdinalIgnoreCase);
    }
}
