using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using PS.AppPlatform.Auth;
using PS.AppPlatform.Hosting;
using PS.AppPlatform.Tenancy;
using PS.Management.Api;
using PS.Management.Registry;
using Xunit;

namespace PS.Management.Tests;

public class InvitationServiceTests
{
    private static RegistryDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<RegistryDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options,
            new PlatformAssemblies().AddContaining<RegistryService>());

    private static ApplicationRegistration Reg(
        string key,
        TenancyMode tenancy,
        params string[] roleNames) =>
        new(key, $"{key} app", tenancy,
            roleNames.Select(n => new AppRoleDefinition(n, n)).ToList(),
            null);

    [Fact]
    public async Task Test5_InvitationLifecycle()
    {
        await using var db = CreateContext();
        var svc = new RegistryService(db);
        var options = new RegistryOptions { InvitationLifetimeMinutes = 10080, PublicBaseUrl = "https://example.com" };

        // Create an app
        await svc.UpsertApplicationAsync(Reg("testapp", TenancyMode.Single, "admin"), default);

        // Create users
        var user = await svc.CreateUserAsync("Test User", null, default);
        var actorUser = await svc.CreateUserAsync("Admin User", null, default);

        // Test: Create a user (unbound). Call CreateInvitationAsync
        Assert.Null(user.BoundUtc);
        var (invId1, token1, expires1) = await svc.CreateInvitationAsync(user.Id, actorUser.Id, options, default);
        Assert.NotEqual(Guid.Empty, invId1);
        Assert.NotEmpty(token1);

        var inv1 = await db.Invitations.FirstAsync(i => i.Id == invId1);
        var expectedHash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token1));
        var expectedHashHex = Convert.ToHexString(expectedHash).ToLower();
        Assert.Equal(expectedHashHex, inv1.TokenHash);

        // Test: Create a second invitation -> first invitation is revoked
        var (invId2, token2, expires2) = await svc.CreateInvitationAsync(user.Id, actorUser.Id, options, default);
        inv1 = await db.Invitations.FirstAsync(i => i.Id == invId1);
        Assert.NotNull(inv1.RevokedUtc);

        // Test: AcceptInvitationAsync with valid token -> user gets BoundUtc, invitation gets AcceptedUtc
        var identity = new IdentityKey("test-oid-123", "test-tid-456");
        await svc.AcceptInvitationAsync(token2, identity, default);

        user = await db.Users.FirstAsync(u => u.Id == user.Id);
        Assert.NotNull(user.BoundUtc);
        Assert.Equal("test-oid-123", user.ObjectId);
        Assert.Equal("test-tid-456", user.IssuerTenantId);

        var inv2 = await db.Invitations.FirstAsync(i => i.Id == invId2);
        Assert.NotNull(inv2.AcceptedUtc);

        // Test: AcceptInvitationAsync again -> 410 invitation_used
        var ex = await Assert.ThrowsAsync<RegistryConflictException>(
            () => svc.AcceptInvitationAsync(token2, identity, default));
        Assert.Equal("invitation_used", ex.Code);

        // Test: Create user, create invitation, manually set ExpiresUtc to past -> preview returns invitation_expired
        var user3 = await svc.CreateUserAsync("User 3", null, default);

        var (invId3, token3, _) = await svc.CreateInvitationAsync(user3.Id, actorUser.Id, options, default);
        var inv3 = await db.Invitations.FirstAsync(i => i.Id == invId3);
        inv3.ExpiresUtc = DateTime.UtcNow.AddSeconds(-1);
        await db.SaveChangesAsync();

        var ex2 = await Assert.ThrowsAsync<RegistryConflictException>(
            () => svc.PreviewInvitationAsync(token3, default));
        Assert.Equal("invitation_expired", ex2.Code);

        // Test: Create user A, create invitation for user A, accept with (oid1, tid1) -> 409 identity_already_registered
        var userA = await svc.CreateUserAsync("User A", null, default);
        var userB = await svc.CreateUserAsync("User B", null, default);
        userB.ObjectId = "oid1";
        userB.IssuerTenantId = "tid1";
        userB.BoundUtc = DateTime.UtcNow;
        db.Users.Update(userB);
        await db.SaveChangesAsync();

        var (invIdA, tokenA, _) = await svc.CreateInvitationAsync(userA.Id, actorUser.Id, options, default);
        var identityA = new IdentityKey("oid1", "tid1");
        var ex3 = await Assert.ThrowsAsync<RegistryConflictException>(
            () => svc.AcceptInvitationAsync(tokenA, identityA, default));
        Assert.Equal("identity_already_registered", ex3.Code);
    }

    [Fact]
    public async Task Test7_PipelineUnregisteredUserCanPreviewInvitation()
    {
        await using var db = CreateContext();
        var svc = new RegistryService(db);
        var options = new RegistryOptions { InvitationLifetimeMinutes = 10080, PublicBaseUrl = "https://example.com" };

        // Create an app
        await svc.UpsertApplicationAsync(Reg("testapp", TenancyMode.Single, "admin"), default);

        // Create users
        var invitedUser = await svc.CreateUserAsync("Invited User", null, default);
        var adminUser = await svc.CreateUserAsync("Admin User", null, default);

        // Create invitation
        var (invId, token, expires) = await svc.CreateInvitationAsync(invitedUser.Id, adminUser.Id, options, default);

        // Test: An unregistered authenticated user can preview invitation (should succeed, not throw)
        var (displayName, applications, expiresUtc) = await svc.PreviewInvitationAsync(token, default);
        Assert.Equal("Invited User", displayName);
        Assert.NotNull(applications);
        Assert.IsType<List<string>>(applications);
    }

    private static readonly RegistryOptions Options1 = new() { PublicBaseUrl = "https://example.test" };

    private static RegistryDbContext OpenContext(string name, params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<RegistryDbContext>()
                .UseInMemoryDatabase(name)
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .AddInterceptors(interceptors)
                .Options,
            new PlatformAssemblies().AddContaining<RegistryService>());

    /// <summary>Runs an action once, after the service has read its data and before its first save.</summary>
    private sealed class BeforeFirstSave(Func<Task> action) : SaveChangesInterceptor
    {
        private Func<Task>? _pending = action;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var run = _pending;
            _pending = null;
            if (run != null)
                await run();
            return result;
        }
    }

    /// <summary>One open invitation; the other request acts just before the second context saves.</summary>
    private static async Task<(RegistryDbContext First, RegistryDbContext Second, Guid UserId, Guid ActorId, Guid InvitationId)> RaceAtSaveAsync(
        Func<RegistryService, Guid, string, Task> otherRequest)
    {
        var name = Guid.NewGuid().ToString();
        var first = OpenContext(name);
        var svc = new RegistryService(first);
        var user = await svc.CreateUserAsync("Invitee", null, default);
        var actor = await svc.CreateUserAsync("Actor", null, default);
        var (invitationId, token, _) = await svc.CreateInvitationAsync(user.Id, actor.Id, Options1, default);

        var second = OpenContext(name, new BeforeFirstSave(() => otherRequest(svc, invitationId, token)));
        return (first, second, user.Id, actor.Id, invitationId);
    }

    /// <summary>Two contexts on one database; the second has already read the open invitation.</summary>
    private static async Task<(RegistryDbContext First, RegistryDbContext Second, Guid UserId, Guid ActorId, Guid InvitationId, string Token)> TwoReadersAsync()
    {
        var name = Guid.NewGuid().ToString();
        var first = OpenContext(name);
        var svc = new RegistryService(first);
        var user = await svc.CreateUserAsync("Invitee", null, default);
        var actor = await svc.CreateUserAsync("Actor", null, default);
        var (invitationId, token, _) = await svc.CreateInvitationAsync(user.Id, actor.Id, Options1, default);

        var second = OpenContext(name);
        await second.Invitations.ToListAsync();
        await second.Users.ToListAsync();
        return (first, second, user.Id, actor.Id, invitationId, token);
    }

    [Fact]
    public async Task Accept_TwoIdentitiesAtTheSameTime_OnlyTheFirstGetsTheAccount()
    {
        var (first, second, userId, _, _, token) = await TwoReadersAsync();
        await using var a = first;
        await using var b = second;

        await new RegistryService(first).AcceptInvitationAsync(token, new IdentityKey("oid-1", "tid"), default);
        var ex = await Assert.ThrowsAsync<RegistryConflictException>(
            () => new RegistryService(second).AcceptInvitationAsync(token, new IdentityKey("oid-2", "tid"), default));

        Assert.Equal("invitation_used", ex.Code);
        first.ChangeTracker.Clear();
        Assert.Equal("oid-1", (await first.Users.SingleAsync(u => u.Id == userId)).ObjectId);
    }

    [Fact]
    public async Task Accept_RevokedAtTheSameTime_IsRefused()
    {
        // The in-memory database does not roll back, so only the answer is checked here.
        var (first, second, _, _, invitationId, token) = await TwoReadersAsync();
        await using var a = first;
        await using var b = second;

        await new RegistryService(first).RevokeInvitationAsync(invitationId, default);

        await Assert.ThrowsAsync<RegistryNotFoundException>(
            () => new RegistryService(second).AcceptInvitationAsync(token, new IdentityKey("oid-2", "tid"), default));
    }

    [Fact]
    public async Task Revoke_AcceptedAtTheSameTime_Returns409_InvitationUsed()
    {
        var (first, second, _, _, invitationId, token) = await TwoReadersAsync();
        await using var a = first;
        await using var b = second;
        await new RegistryService(first).AcceptInvitationAsync(token, new IdentityKey("oid-1", "tid"), default);

        var endpoints = new InvitationEndpoints(new RegistryService(second), second, Options.Create(Options1));
        var result = await endpoints.RevokeInvitationAsync(new DefaultHttpContext().Request, invitationId, default);

        var conflict = Assert.IsType<ConflictObjectResult>(result);
        Assert.Contains("invitation_used", conflict.Value!.ToString());
    }

    [Fact]
    public async Task Create_AcceptedAtTheSameTime_IsRefused_AlreadyBound()
    {
        var (first, second, userId, actorId, _) = await RaceAtSaveAsync(
            (svc, _, token) => svc.AcceptInvitationAsync(token, new IdentityKey("oid-1", "tid"), default));
        await using var a = first;
        await using var b = second;

        var ex = await Assert.ThrowsAsync<RegistryConflictException>(
            () => new RegistryService(second).CreateInvitationAsync(userId, actorId, Options1, default));

        Assert.Equal("already_bound", ex.Code);
    }

    [Fact]
    public async Task Create_RevokedAtTheSameTime_StillGivesANewInvitation()
    {
        var (first, second, userId, actorId, invitationId) = await RaceAtSaveAsync(
            (svc, id, _) => svc.RevokeInvitationAsync(id, default));
        await using var a = first;
        await using var b = second;

        var created = await new RegistryService(second).CreateInvitationAsync(userId, actorId, Options1, default);

        Assert.NotEqual(invitationId, created.invitationId);
    }
}
