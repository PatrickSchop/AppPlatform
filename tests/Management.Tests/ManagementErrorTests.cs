using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PS.AppPlatform.Auth;
using PS.AppPlatform.Hosting;
using PS.AppPlatform.Tenancy;
using PS.Management.Api;
using PS.Management.Registry;
using Xunit;

namespace PS.Management.Tests;

public class ManagementErrorTests
{
    private static RegistryDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<RegistryDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options,
            new PlatformAssemblies().AddContaining<RegistryService>());

    private static HttpRequest CreateRequestWithClaimsAndBody(string oid, string tid, object? body, string? queryString = null)
    {
        var context = new DefaultHttpContext();
        var claims = new List<Claim>
        {
            new Claim("oid", oid),
            new Claim("tid", tid),
        };
        context.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test", "name", "roles"));

        if (body != null)
        {
            var ms = new MemoryStream();
            JsonSerializer.Serialize(ms, body, JsonSerializerOptions.Web);
            ms.Position = 0;
            context.Request.Body = ms;
        }

        if (!string.IsNullOrEmpty(queryString))
        {
            context.Request.QueryString = new QueryString(queryString);
        }

        return context.Request;
    }

    private static (int Status, string? Error) Read(IActionResult result)
    {
        var body = Assert.IsAssignableFrom<ObjectResult>(result);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(body.Value));
        return (body.StatusCode ?? 200, json.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task PatchApplication_DisableManagement_Returns409_CannotDisableManagement()
    {
        await using var db = CreateContext();
        var svc = new RegistryService(db);
        await svc.UpsertApplicationAsync(
            new ApplicationRegistration("management", "Management", TenancyMode.Single,
                [new AppRoleDefinition("admin", "Admin")], null),
            default);
        var app = await db.Applications.FirstAsync(a => a.Key == "management");
        var options = new RegistryOptions { PublicBaseUrl = "https://example.test" };
        var endpoints = new AdminEndpoints(svc, db, Options.Create(options), new MockLogger<AdminEndpoints>());

        var req = CreateRequestWithClaimsAndBody(Guid.NewGuid().ToString(), Guid.NewGuid().ToString(),
            new { isDisabled = true });

        var result = await endpoints.PatchApplicationAsync(req, app.Id.ToString(), default);
        var (status, error) = Read(result);
        Assert.Equal(409, status);
        Assert.Equal("cannot_disable_management", error);
    }

    [Fact]
    public async Task CreateTenant_UnknownApplicationId_Returns404_NotFound()
    {
        await using var db = CreateContext();
        var svc = new RegistryService(db);
        var options = new RegistryOptions { PublicBaseUrl = "https://example.test" };
        var endpoints = new AdminEndpoints(svc, db, Options.Create(options), new MockLogger<AdminEndpoints>());

        var unknownAppId = Guid.NewGuid();
        var req = CreateRequestWithClaimsAndBody(Guid.NewGuid().ToString(), Guid.NewGuid().ToString(),
            new { name = "x" });

        var result = await endpoints.CreateTenantAsync(req, unknownAppId.ToString(), default);
        var (status, error) = Read(result);
        Assert.Equal(404, status);
        Assert.Equal("not_found", error);
    }

    [Fact]
    public async Task PreviewInvitation_UnknownToken_Returns404_NotFound()
    {
        await using var db = CreateContext();
        var svc = new RegistryService(db);
        var options = new RegistryOptions { PublicBaseUrl = "https://example.test" };
        var endpoints = new InvitationEndpoints(svc, db, Options.Create(options));

        var req = CreateRequestWithClaimsAndBody(Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), null);

        var result = await endpoints.PreviewInvitationAsync(req, "no-such-token", default);
        var (status, error) = Read(result);
        Assert.Equal(404, status);
        Assert.Equal("not_found", error);
    }

    [Fact]
    public async Task PreviewInvitation_Expired_Returns410_InvitationExpired()
    {
        await using var db = CreateContext();
        var svc = new RegistryService(db);
        await svc.UpsertApplicationAsync(
            new ApplicationRegistration("management", "Management", TenancyMode.Single,
                [new AppRoleDefinition("admin", "Admin")], null),
            default);
        var actor = await svc.CreateUserAsync("Actor", null, default);
        var created = await svc.CreateInvitedUserAsync(
            (await db.Applications.FirstAsync(a => a.Key == "management")).Id,
            null, [], "Invitee", null, actor.Id, new RegistryOptions { PublicBaseUrl = "https://example.test" }, default);
        // Force the invitation to expire
        var invitation = await db.Invitations.SingleAsync(i => i.Id == created.InvitationId);
        invitation.ExpiresUtc = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();

        var options = new RegistryOptions { PublicBaseUrl = "https://example.test" };
        var endpoints = new InvitationEndpoints(svc, db, Options.Create(options));
        var req = CreateRequestWithClaimsAndBody(Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), null);

        var result = await endpoints.PreviewInvitationAsync(req, created.Token, default);
        var (status, error) = Read(result);
        Assert.Equal(410, status);
        Assert.Equal("invitation_expired", error);
    }

    [Fact]
    public async Task AcceptInvitation_SecondTime_Returns410_InvitationUsed()
    {
        await using var db = CreateContext();
        var svc = new RegistryService(db);
        await svc.UpsertApplicationAsync(
            new ApplicationRegistration("management", "Management", TenancyMode.Single,
                [new AppRoleDefinition("admin", "Admin")], null),
            default);
        var managementApp = await db.Applications.FirstAsync(a => a.Key == "management");
        var actor = await svc.CreateUserAsync("Actor", null, default);
        var created = await svc.CreateInvitedUserAsync(
            managementApp.Id, null, [], "Invitee", null, actor.Id,
            new RegistryOptions { PublicBaseUrl = "https://example.test" }, default);

        var oid = Guid.NewGuid().ToString();
        var tid = Guid.NewGuid().ToString();

        // Accept once
        var options = new RegistryOptions { PublicBaseUrl = "https://example.test" };
        var endpoints = new InvitationEndpoints(svc, db, Options.Create(options));
        var req1 = CreateRequestWithClaimsAndBody(oid, tid, null);
        req1.HttpContext.RequestServices = new ServiceCollection().BuildServiceProvider();
        var first = await endpoints.AcceptInvitationAsync(req1, created.Token, default);
        Assert.IsAssignableFrom<ObjectResult>(first);
        Assert.Equal(200, ((ObjectResult)first).StatusCode);

        // Accept a second time with a request that has RequestServices so the eviction try-block is satisfied
        var req2 = CreateRequestWithClaimsAndBody(oid, tid, null);
        req2.HttpContext.RequestServices = new ServiceCollection().BuildServiceProvider();
        var second = await endpoints.AcceptInvitationAsync(req2, created.Token, default);
        var (status, error) = Read(second);
        Assert.Equal(410, status);
        Assert.Equal("invitation_used", error);
    }

    [Fact]
    public async Task AcceptInvitation_IdentityAlreadyRegistered_Returns409_IdentityAlreadyRegistered()
    {
        await using var db = CreateContext();
        var svc = new RegistryService(db);
        await svc.UpsertApplicationAsync(
            new ApplicationRegistration("management", "Management", TenancyMode.Single,
                [new AppRoleDefinition("admin", "Admin")], null),
            default);
        var actor = await svc.CreateUserAsync("Actor", null, default);
        var created = await svc.CreateInvitedUserAsync(
            (await db.Applications.FirstAsync(a => a.Key == "management")).Id,
            null, [], "Invitee", null, actor.Id, new RegistryOptions { PublicBaseUrl = "https://example.test" }, default);

        // Existing user with the same (oid, tid)
        var existing = await svc.CreateUserAsync("Existing", null, default);
        existing.ObjectId = "00000000-0000-0000-3a07-fe3e675110b9";
        existing.IssuerTenantId = "9188040d-6c67-4c5b-b112-36a304b66dad";
        existing.BoundUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();

        var options = new RegistryOptions { PublicBaseUrl = "https://example.test" };
        var endpoints = new InvitationEndpoints(svc, db, Options.Create(options));
        var req = CreateRequestWithClaimsAndBody(existing.ObjectId, existing.IssuerTenantId!, null);
        req.HttpContext.RequestServices = new ServiceCollection().BuildServiceProvider();

        var result = await endpoints.AcceptInvitationAsync(req, created.Token, default);
        var (status, error) = Read(result);
        Assert.Equal(409, status);
        Assert.Equal("identity_already_registered", error);
    }

    [Fact]
    public async Task InvitationFunctions_RevokeInvitation_BadId_Returns400_InvalidIds()
    {
        var endpoints = new InvitationEndpoints(new RegistryService(CreateContext()), CreateContext(),
            Options.Create(new RegistryOptions { PublicBaseUrl = "https://example.test" }));
        var fns = new InvitationFunctions(endpoints);
        var req = CreateRequestWithClaimsAndBody(Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), null);

        var result = await fns.RevokeInvitation(req, "not-a-guid");
        var (status, error) = Read(result);
        Assert.Equal(400, status);
        Assert.Equal("invalid_ids", error);
    }

    [Fact]
    public async Task AddMember_DeprecatedRole_Returns400_DeprecatedRole()
    {
        await using var db = CreateContext();
        var svc = new RegistryService(db);
        await svc.UpsertApplicationAsync(
            new ApplicationRegistration("app", "App", TenancyMode.Single,
                [new AppRoleDefinition("admin", "Admin")], null),
            default);
        var app = await db.Applications.FirstAsync(a => a.Key == "app");
        var role = await db.Roles.FirstAsync(r => r.ApplicationId == app.Id && r.Name == "admin");
        role.IsDeprecated = true;
        await db.SaveChangesAsync();
        var user = await svc.CreateUserAsync("U", null, default);
        var tenantId = (await db.Tenants.FirstAsync(t => t.ApplicationId == app.Id)).Id;
        var team = await db.Teams.FirstAsync(t => t.TenantId == tenantId);

        var options = new RegistryOptions { PublicBaseUrl = "https://example.test" };
        var endpoints = new AdminEndpoints(svc, db, Options.Create(options), new MockLogger<AdminEndpoints>());
        var req = CreateRequestWithClaimsAndBody(Guid.NewGuid().ToString(), Guid.NewGuid().ToString(),
            new { userId = user.Id, roleIds = new[] { role.Id } });

        var result = await endpoints.AddMemberAsync(req, app.Id.ToString(),
            team.TenantId.ToString(), team.Id.ToString(), default);
        var (status, error) = Read(result);
        Assert.Equal(400, status);
        Assert.Equal("deprecated_role", error);
    }

    [Fact]
    public void ManagementErrors_AllConstants_AreLowerSnakeCase_AndUnique()
    {
        var fields = typeof(ManagementErrors).GetFields(BindingFlags.Public | BindingFlags.Static);
        Assert.NotEmpty(fields);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pattern = new System.Text.RegularExpressions.Regex("^[a-z]+(_[a-z]+)*$");
        foreach (var f in fields)
        {
            var value = (string?)f.GetRawConstantValue();
            Assert.NotNull(value);
            Assert.Matches(pattern, value);
            Assert.True(seen.Add(value), $"Duplicate code: {value}");
        }
    }

    [Fact]
    public async Task PatchUser_DisableLastAdmin_Returns409_LastAdmin()
    {
        await using var db = CreateContext();
        var svc = new RegistryService(db);
        await svc.UpsertApplicationAsync(
            new ApplicationRegistration("management", "Management", TenancyMode.Single,
                [new AppRoleDefinition("admin", "Admin")], null),
            default);
        var adminId = await svc.EnsureAdminAsync(new IdentityKey("oid", "tid"), "Admin", default);
        var app = await db.Applications.FirstAsync(a => a.Key == "management");
        var endpoints = new AdminEndpoints(svc, db,
            Options.Create(new RegistryOptions { PublicBaseUrl = "https://example.test" }), new MockLogger<AdminEndpoints>());
        var req = CreateRequestWithClaimsAndBody("oid", "tid", new { isDisabled = true });

        var (status, error) = Read(await endpoints.PatchUserAsync(req, app.Id.ToString(), adminId.ToString(), default));

        Assert.Equal(409, status);
        Assert.Equal("last_admin", error);
    }
}
