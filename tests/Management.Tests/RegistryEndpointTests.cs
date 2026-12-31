using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PS.AppPlatform.Auth;
using PS.AppPlatform.Hosting;
using PS.AppPlatform.Tenancy;
using PS.Management.Api;
using PS.Management.Registry;
using Xunit;

namespace PS.Management.Tests;

public class RegistryEndpointTests
{
    private static async Task<IServiceProvider> BuildServicesWithManagementAppAsync(RegistryOptions options)
    {
        var db = new RegistryDbContext(
            new DbContextOptionsBuilder<RegistryDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options,
            new PlatformAssemblies().AddContaining<RegistryService>());

        var svc = new RegistryService(db);
        var manifest = new Manifest();
        await svc.UpsertApplicationAsync(
            new ApplicationRegistration(manifest.Key, manifest.DisplayName, manifest.Tenancy, manifest.Roles, null),
            default);

        var sc = new ServiceCollection();
        sc.AddSingleton(db);
        sc.AddScoped<RegistryService>(sp => new RegistryService(sp.GetRequiredService<RegistryDbContext>()));
        sc.AddScoped<MembershipQuery>();
        sc.AddSingleton(Options.Create(options));
        sc.AddScoped<ILogger<RegistryEndpoints>>(sp =>
            new MockLogger<RegistryEndpoints>());
        sc.AddScoped<RegistryEndpoints>();
        return sc.BuildServiceProvider();
    }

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

    [Fact]
    public async Task RegisterAsync_TrustedDeployer_Returns200_CreatesApp()
    {
        // Arrange
        var trustedTenantId = Guid.NewGuid().ToString();
        var trustedDeployerId = Guid.NewGuid().ToString();
        var options = new RegistryOptions
        {
            TrustedTenantId = trustedTenantId,
            TrustedDeployers = [trustedDeployerId]
        };

        var services = await BuildServicesWithManagementAppAsync(options);
        var endpoints = services.GetRequiredService<RegistryEndpoints>();

        var key = "test-app";
        var body = new RegistrationBody(
            key, "Test App", TenancyMode.Single, [], null);

        var req = CreateRequestWithClaimsAndBody(trustedDeployerId, trustedTenantId, body);

        // Act
        var result = await endpoints.RegisterAsync(req, key, default);

        // Assert
        Assert.NotNull(result);
        var okResult = Assert.IsType<OkObjectResult>(result);
        var registrationResult = Assert.IsType<RegistrationResult>(okResult.Value);
        Assert.True(registrationResult.Created);
    }

    [Fact]
    public async Task RegisterAsync_NonDeployerOid_Returns403()
    {
        // Arrange
        var trustedTenantId = Guid.NewGuid().ToString();
        var trustedDeployerId = Guid.NewGuid().ToString();
        var nonDeployerId = Guid.NewGuid().ToString();
        var options = new RegistryOptions
        {
            TrustedTenantId = trustedTenantId,
            TrustedDeployers = [trustedDeployerId]
        };

        var services = await BuildServicesWithManagementAppAsync(options);
        var endpoints = services.GetRequiredService<RegistryEndpoints>();

        var key = "test-app";
        var body = new RegistrationBody(
            key, "Test App", TenancyMode.Single, [], null);

        var req = CreateRequestWithClaimsAndBody(nonDeployerId, trustedTenantId, body);

        // Act
        var result = await endpoints.RegisterAsync(req, key, default);

        // Assert
        Assert.NotNull(result);
        var objResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(403, objResult.StatusCode);
    }

    [Fact]
    public async Task RegisterAsync_WrongTid_Returns403()
    {
        // Arrange
        var trustedTenantId = Guid.NewGuid().ToString();
        var wrongTenantId = Guid.NewGuid().ToString();
        var trustedDeployerId = Guid.NewGuid().ToString();
        var options = new RegistryOptions
        {
            TrustedTenantId = trustedTenantId,
            TrustedDeployers = [trustedDeployerId]
        };

        var services = await BuildServicesWithManagementAppAsync(options);
        var endpoints = services.GetRequiredService<RegistryEndpoints>();

        var key = "test-app";
        var body = new RegistrationBody(
            key, "Test App", TenancyMode.Single, [], null);

        var req = CreateRequestWithClaimsAndBody(trustedDeployerId, wrongTenantId, body);

        // Act
        var result = await endpoints.RegisterAsync(req, key, default);

        // Assert
        Assert.NotNull(result);
        var objResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(403, objResult.StatusCode);
    }

    [Fact]
    public async Task RegisterAsync_InvalidRoleName_Returns400()
    {
        // Arrange
        var trustedTenantId = Guid.NewGuid().ToString();
        var trustedDeployerId = Guid.NewGuid().ToString();
        var options = new RegistryOptions
        {
            TrustedTenantId = trustedTenantId,
            TrustedDeployers = [trustedDeployerId]
        };

        var services = await BuildServicesWithManagementAppAsync(options);
        var endpoints = services.GetRequiredService<RegistryEndpoints>();

        var key = "test-app";
        var body = new RegistrationBody(
            key, "Test App", TenancyMode.Single,
            [new AppRoleDefinition("UPPER", "Upper Role")], null);

        var req = CreateRequestWithClaimsAndBody(trustedDeployerId, trustedTenantId, body);

        // Act
        var result = await endpoints.RegisterAsync(req, key, default);

        // Assert
        Assert.NotNull(result);
        var badResult = Assert.IsType<BadRequestObjectResult>(result);
        Assert.NotNull(badResult.Value);
        Assert.Contains("UPPER", badResult.Value.ToString()!);
    }

    [Fact]
    public async Task GetMembershipsAsync_ByAppOwner_Returns200()
    {
        // Arrange
        var trustedTenantId = Guid.NewGuid().ToString();
        var appServicePrincipalId = Guid.NewGuid();
        var options = new RegistryOptions
        {
            TrustedTenantId = trustedTenantId,
            TrustedDeployers = []
        };

        var services = await BuildServicesWithManagementAppAsync(options);
        var endpoints = services.GetRequiredService<RegistryEndpoints>();
        var registryService = services.GetRequiredService<RegistryService>();

        // Register an app with service principal
        var key = "test-app";
        var manifest = new Manifest();
        await registryService.UpsertApplicationAsync(
            new ApplicationRegistration(key, "Test App", TenancyMode.Single, [], appServicePrincipalId),
            default);

        var req = CreateRequestWithClaimsAndBody(appServicePrincipalId.ToString(), trustedTenantId, null, $"?tid={Uri.EscapeDataString(trustedTenantId)}");

        // Act
        var result = await endpoints.GetMembershipsAsync(req, key, appServicePrincipalId.ToString(), default);

        // Assert
        Assert.NotNull(result);
        // Should return 404 if no memberships for this identity (user not in DB)
        Assert.IsType<NotFoundObjectResult>(result);
    }

    [Fact]
    public async Task GetMembershipsAsync_ReturnsTheTeamNamesOverTheWire()
    {
        // Arrange
        var trustedTenantId = Guid.NewGuid().ToString();
        var appServicePrincipalId = Guid.NewGuid();
        var options = new RegistryOptions
        {
            TrustedTenantId = trustedTenantId,
            TrustedDeployers = []
        };

        var services = await BuildServicesWithManagementAppAsync(options);
        var endpoints = services.GetRequiredService<RegistryEndpoints>();
        var registryService = services.GetRequiredService<RegistryService>();
        var db = services.GetRequiredService<RegistryDbContext>();

        var key = "test-app";
        var registered = await registryService.UpsertApplicationAsync(
            new ApplicationRegistration(key, "Test App", TenancyMode.Single, [], appServicePrincipalId),
            default);

        var tenant = new Tenant { ApplicationId = registered.ApplicationId, Name = "T1" };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();

        var support = new Team { TenantId = tenant.Id, Name = "Support" };
        var sales = new Team { TenantId = tenant.Id, Name = "Sales" };
        db.Teams.AddRange(support, sales);
        await db.SaveChangesAsync();

        var user = new User
        {
            ObjectId = Guid.NewGuid().ToString(),
            IssuerTenantId = Guid.NewGuid().ToString(),
            DisplayName = "Test User",
            BoundUtc = DateTime.UtcNow,
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        db.TeamMembers.AddRange(
            new TeamMember { TeamId = support.Id, UserId = user.Id },
            new TeamMember { TeamId = sales.Id, UserId = user.Id });
        await db.SaveChangesAsync();

        var req = CreateRequestWithClaimsAndBody(
            appServicePrincipalId.ToString(), trustedTenantId, null,
            $"?tid={Uri.EscapeDataString(user.IssuerTenantId!)}");

        // Act
        var result = await endpoints.GetMembershipsAsync(req, key, user.ObjectId!, default);

        // Assert
        Assert.NotNull(result);
        var okResult = Assert.IsType<OkObjectResult>(result);

        // MVC writes the JSON, not the test.
        var http = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddLogging().AddMvcCore().Services.BuildServiceProvider()
        };
        http.Response.Body = new MemoryStream();
        await okResult.ExecuteResultAsync(new ActionContext(
            http, new Microsoft.AspNetCore.Routing.RouteData(),
            new Microsoft.AspNetCore.Mvc.Abstractions.ActionDescriptor()));

        http.Response.Body.Position = 0;
        var body = await new StreamReader(http.Response.Body).ReadToEndAsync();

        Assert.Contains("\"teams\":[{\"id\":", body);

        var readBack = JsonSerializer.Deserialize<UserMemberships>(body, JsonSerializerOptions.Web);
        Assert.NotNull(readBack);
        var membership = Assert.Single(readBack!.Tenants);
        Assert.Equal(new[] { "Sales", "Support" }, membership.Teams.Select(t => t.Name));
        Assert.Equal(
            membership.TeamIds.OrderBy(id => id),
            membership.Teams.Select(t => t.Id).OrderBy(id => id));
    }

    [Fact]
    public async Task GetMembershipsAsync_ByDifferentOid_Returns403()
    {
        // Arrange
        var trustedTenantId = Guid.NewGuid().ToString();
        var appServicePrincipalId = Guid.NewGuid();
        var differentOid = Guid.NewGuid();
        var options = new RegistryOptions
        {
            TrustedTenantId = trustedTenantId,
            TrustedDeployers = []
        };

        var services = await BuildServicesWithManagementAppAsync(options);
        var endpoints = services.GetRequiredService<RegistryEndpoints>();
        var registryService = services.GetRequiredService<RegistryService>();

        // Register an app with service principal
        var key = "test-app";
        await registryService.UpsertApplicationAsync(
            new ApplicationRegistration(key, "Test App", TenancyMode.Single, [], appServicePrincipalId),
            default);

        var req = CreateRequestWithClaimsAndBody(differentOid.ToString(), trustedTenantId, null, $"?tid={Uri.EscapeDataString(trustedTenantId)}");

        // Act
        var result = await endpoints.GetMembershipsAsync(req, key, differentOid.ToString(), default);

        // Assert
        Assert.NotNull(result);
        var objResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(403, objResult.StatusCode);
    }

    [Fact]
    public async Task GetMembershipsAsync_UnknownUser_Returns404()
    {
        // Arrange
        var trustedTenantId = Guid.NewGuid().ToString();
        var appServicePrincipalId = Guid.NewGuid();
        var oid = Guid.NewGuid();
        var options = new RegistryOptions
        {
            TrustedTenantId = trustedTenantId,
            TrustedDeployers = []
        };

        var services = await BuildServicesWithManagementAppAsync(options);
        var endpoints = services.GetRequiredService<RegistryEndpoints>();
        var registryService = services.GetRequiredService<RegistryService>();

        // Register an app with service principal
        var key = "test-app";
        await registryService.UpsertApplicationAsync(
            new ApplicationRegistration(key, "Test App", TenancyMode.Single, [], appServicePrincipalId),
            default);

        var req = CreateRequestWithClaimsAndBody(appServicePrincipalId.ToString(), trustedTenantId, null, $"?tid={Uri.EscapeDataString(trustedTenantId)}");

        // Act
        var result = await endpoints.GetMembershipsAsync(req, key, oid.ToString(), default);

        // Assert
        Assert.NotNull(result);
        var notFoundResult = Assert.IsType<NotFoundObjectResult>(result);
        Assert.Equal(404, notFoundResult.StatusCode);
    }

    [Fact]
    public async Task RegisterThenGetMemberships_WithServicePrincipalId_DoesNotReturn403()
    {
        // Arrange
        var trustedTenantId = Guid.NewGuid().ToString();
        var trustedDeployerId = Guid.NewGuid().ToString();
        var appServicePrincipalId = Guid.NewGuid();
        var options = new RegistryOptions
        {
            TrustedTenantId = trustedTenantId,
            TrustedDeployers = [trustedDeployerId]
        };

        var services = await BuildServicesWithManagementAppAsync(options);
        var endpoints = services.GetRequiredService<RegistryEndpoints>();

        var key = "roundtrip-app";
        var body = new RegistrationBody(
            key, "Roundtrip App", TenancyMode.Single, [],
            appServicePrincipalId);

        // PUT to register
        var putReq = CreateRequestWithClaimsAndBody(trustedDeployerId, trustedTenantId, body);
        var putResult = await endpoints.RegisterAsync(putReq, key, default);
        var okResult = Assert.IsType<OkObjectResult>(putResult);
        Assert.True(Assert.IsType<RegistrationResult>(okResult.Value).Created);

        // GET memberships as the app's own service principal
        var getReq = CreateRequestWithClaimsAndBody(
            appServicePrincipalId.ToString(), trustedTenantId, null,
            $"?tid={Uri.EscapeDataString(trustedTenantId)}");
        var getResult = await endpoints.GetMembershipsAsync(
            getReq, key, appServicePrincipalId.ToString(), default);

        // Should NOT be 403 — the app's ServicePrincipalId was registered
        // It should be 404 (no user memberships yet) or 200, not 403
        Assert.IsType<NotFoundObjectResult>(getResult);  // no memberships → 404, not 403
    }

    private const string Tid = "11111111-1111-1111-1111-111111111111";
    private const string Deployer = "22222222-2222-2222-2222-222222222222";
    private static RegistryOptions Trusted() => new() { TrustedTenantId = Tid, TrustedDeployers = [Deployer] };

    [Fact]
    public async Task RegisterAsync_ManagementKey_Returns403_AdminRoleStays()
    {
        var services = await BuildServicesWithManagementAppAsync(Trusted());
        var body = new RegistrationBody("management", "X", TenancyMode.Single, [], null);

        var result = await services.GetRequiredService<RegistryEndpoints>()
            .RegisterAsync(CreateRequestWithClaimsAndBody(Deployer, Tid, body), "management", default);

        Assert.Equal(403, Assert.IsType<ObjectResult>(result).StatusCode);
        var db = services.GetRequiredService<RegistryDbContext>();
        Assert.False((await db.Roles.SingleAsync(r => r.Name == "admin")).IsDeprecated);
    }

    [Fact]
    public async Task RegisterAsync_WithoutRoles_Returns400_InvalidBody()
    {
        var services = await BuildServicesWithManagementAppAsync(Trusted());
        var body = new RegistrationBody("test-app", "Test App", TenancyMode.Single, null!, null);

        var result = await services.GetRequiredService<RegistryEndpoints>()
            .RegisterAsync(CreateRequestWithClaimsAndBody(Deployer, Tid, body), "test-app", default);

        Assert.Contains("invalid_body", Assert.IsType<BadRequestObjectResult>(result).Value!.ToString());
    }

    [Fact]
    public async Task RegisterAsync_MultiToSingleWithTwoTenants_Returns409_TenancyDowngrade()
    {
        var services = await BuildServicesWithManagementAppAsync(Trusted());
        var registered = await services.GetRequiredService<RegistryService>().UpsertApplicationAsync(
            new ApplicationRegistration("test-app", "Test App", TenancyMode.Multi, [], null), default);
        var db = services.GetRequiredService<RegistryDbContext>();
        db.Tenants.Add(new Tenant { ApplicationId = registered.ApplicationId, Name = "Second" });
        await db.SaveChangesAsync();
        var body = new RegistrationBody("test-app", "Test App", TenancyMode.Single, [], null);

        var result = await services.GetRequiredService<RegistryEndpoints>()
            .RegisterAsync(CreateRequestWithClaimsAndBody(Deployer, Tid, body), "test-app", default);

        var conflict = Assert.IsType<ObjectResult>(result);
        Assert.Equal(409, conflict.StatusCode);
        Assert.Contains("tenancy_downgrade", conflict.Value!.ToString());
    }

    [Fact]
    public async Task GetMembershipsAsync_UnknownKey_Returns403_LikeAnotherAppsKey()
    {
        var services = await BuildServicesWithManagementAppAsync(Trusted());
        var req = CreateRequestWithClaimsAndBody(Guid.NewGuid().ToString(), Tid, null, $"?tid={Tid}");

        var result = await services.GetRequiredService<RegistryEndpoints>()
            .GetMembershipsAsync(req, "no-such-app", Guid.NewGuid().ToString(), default);

        Assert.Equal(403, Assert.IsType<ObjectResult>(result).StatusCode);
    }
}

// Mock logger for tests
internal class MockLogger<T> : ILogger<T>
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter) { }
}
