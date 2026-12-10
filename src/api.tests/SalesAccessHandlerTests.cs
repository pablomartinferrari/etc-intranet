using System.Security.Claims;
using Intranet.Api.Cleat;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Xunit;

namespace Intranet.Api.Tests;

public class SalesAccessHandlerTests
{
    [Fact]
    public async Task EnforceOffAllowsAnyAuthenticatedUserReadAndWrite()
    {
        var handler = Handler(enforce: false);
        var user = User();

        Assert.True(await Succeeds(handler, user, write: false));
        Assert.True(await Succeeds(handler, user, write: true));
    }

    [Fact]
    public async Task EnforceOffStillRejectsAnonymous()
    {
        var handler = Handler(enforce: false);
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());

        Assert.False(await Succeeds(handler, anonymous, write: false));
        Assert.False(await Succeeds(handler, anonymous, write: true));
    }

    [Fact]
    public async Task EnforceOnReadRequiresSalesReadOrWrite()
    {
        var handler = Handler(enforce: true);

        Assert.False(await Succeeds(handler, User(), write: false));
        Assert.True(await Succeeds(handler, User(SalesRoles.Read), write: false));
        Assert.True(await Succeeds(handler, User(SalesRoles.Write), write: false));
        Assert.False(await Succeeds(handler, User(SalesRoles.Read), write: true));
        Assert.True(await Succeeds(handler, User(SalesRoles.Write), write: true));
    }

    [Fact]
    public void PromptLibraryCreateNeedsWriteWhenEnforceOn()
    {
        var optionsOff = new SalesOptions { EnforceRoles = false };
        var optionsOn = new SalesOptions { EnforceRoles = true };
        var signedIn = User();
        var reader = User(SalesRoles.Read);
        var writer = User(SalesRoles.Write);

        Assert.True(PromptLibraryAccess.CanCreate(optionsOff, signedIn));
        Assert.False(PromptLibraryAccess.CanCreate(optionsOn, signedIn));
        Assert.False(PromptLibraryAccess.CanCreate(optionsOn, reader));
        Assert.True(PromptLibraryAccess.CanCreate(optionsOn, writer));
    }

    [Fact]
    public void PromptLibraryEditAllowsOwnerOrWriteWhenEnforceOn()
    {
        var optionsOn = new SalesOptions { EnforceRoles = true };
        var optionsOff = new SalesOptions { EnforceRoles = false };
        var owner = UserWithOid("oid-pat");
        var other = UserWithOid("oid-other", SalesRoles.Read);
        var writer = UserWithOid("oid-other", SalesRoles.Write);

        Assert.True(PromptLibraryAccess.CanEdit(optionsOff, other, "oid-pat", ownedByMe: false));
        Assert.True(PromptLibraryAccess.CanEdit(optionsOn, owner, "oid-pat", ownedByMe: false));
        Assert.True(PromptLibraryAccess.CanEdit(optionsOn, other, ownerUserId: null, ownedByMe: true));
        Assert.False(PromptLibraryAccess.CanEdit(optionsOn, other, ownerUserId: null, ownedByMe: false));
        Assert.False(PromptLibraryAccess.CanEdit(optionsOn, other, "oid-pat", ownedByMe: false));
        Assert.True(PromptLibraryAccess.CanEdit(optionsOn, writer, "oid-pat", ownedByMe: false));
    }

    [Fact]
    public async Task RolesClaimMapsToSalesWrite()
    {
        var handler = Handler(enforce: true);
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("roles", SalesRoles.Write), new Claim(ClaimTypes.Name, "pat")],
            authenticationType: "test"));

        Assert.True(await Succeeds(handler, user, write: true));
    }

    private static SalesAccessHandler Handler(bool enforce) =>
        new(Options.Create(new SalesOptions { EnforceRoles = enforce }));

    private static ClaimsPrincipal User(params string[] roles) => UserWithOid(null, roles);

    private static ClaimsPrincipal UserWithOid(string? oid, params string[] roles)
    {
        var claims = new List<Claim> { new(ClaimTypes.Name, "pat@etc.example") };
        if (!string.IsNullOrWhiteSpace(oid))
        {
            claims.Add(new Claim("oid", oid));
        }

        claims.AddRange(roles.Select(role => new Claim(ClaimTypes.Role, role)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType: "test"));
    }

    private static async Task<bool> Succeeds(SalesAccessHandler handler, ClaimsPrincipal user, bool write)
    {
        var context = new AuthorizationHandlerContext(
            [new SalesAccessRequirement(write)],
            user,
            resource: null);
        await handler.HandleAsync(context);
        return context.HasSucceeded;
    }
}
