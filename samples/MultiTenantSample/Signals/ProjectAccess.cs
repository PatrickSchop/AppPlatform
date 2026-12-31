using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using MultiTenantSample.Data;
using PS.AppPlatform.Data;

namespace MultiTenantSample.Signals;

/// <summary>
/// Decides what a share token opens and which tenant owns a project. The platform calls the
/// resolver on every wait, so the answers are cached for 30 seconds, also the refusals.
/// </summary>
public sealed class ProjectAccess : IDisposable
{
    /// <summary>How long an answer stays in the cache.</summary>
    private static readonly TimeSpan CacheTime = TimeSpan.FromSeconds(30);

    /// <summary>A token longer than this is refused without a query.</summary>
    public const int MaxTokenLength = 100;

    /// <summary>How many answers the cache holds; every answer takes one slot.</summary>
    private const int CacheSizeLimit = 10_000;

    private readonly IServiceScopeFactory _scopeFactory;

    /// <summary>
    /// A cache of its own, with a limit on the number of answers, so that made-up tokens cannot
    /// fill the memory. The key of a token is its hash, never the token itself.
    /// </summary>
    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = CacheSizeLimit });

    public ProjectAccess(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    /// <summary>The project and tenant that a share token opens, or null.</summary>
    public async Task<ProjectShare?> FindShareAsync(string? token, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(token) || token.Length > MaxTokenLength)
        {
            return null;
        }

        var hash = HashToken(token);
        if (_cache.TryGetValue(hash, out ShareAnswer? cached) && cached is not null)
        {
            return cached.Share;
        }

        ProjectShare? share;
        using (var scope = _scopeFactory.CreateScope())
        {
            // The share is looked up before a tenant is known, so the factory has no tenant filter.
            var factory = scope.ServiceProvider.GetRequiredService<IUnscopedDbContextFactory<AppDbContext>>();
            await using var db = await factory.CreateDbContextAsync(ct);
            share = await db.ProjectShares.AsNoTracking().FirstOrDefaultAsync(s => s.TokenHash == hash, ct);
        }

        // The refusal is cached too, so that a made-up token costs one query and not one per wait.
        _cache.Set(hash, new ShareAnswer(share), new MemoryCacheEntryOptions
        {
            Size = 1,
            AbsoluteExpirationRelativeToNow = CacheTime
        });

        return share;
    }

    /// <summary>Whether the tenant owns the project.</summary>
    public async Task<bool> OwnsAsync(Guid tenantId, Guid projectId, CancellationToken ct)
    {
        // The key holds the tenant and the project of the question, never a token.
        var key = $"owns:{tenantId:N}:{projectId:N}";
        if (_cache.TryGetValue(key, out OwnsAnswer? cached) && cached is not null)
        {
            return cached.Owns;
        }

        bool owns;
        using (var scope = _scopeFactory.CreateScope())
        {
            var factory = scope.ServiceProvider.GetRequiredService<IScopedDbContextFactory<AppDbContext>>();
            await using var db = factory.CreateForTenant(tenantId);
            owns = await db.Projects.AsNoTracking().AnyAsync(p => p.Id == projectId, ct);
        }

        // The answer is cached too, also a "no": the platform calls the resolver on every wait,
        // so a made-up project id must not cost a query every time.
        _cache.Set(key, new OwnsAnswer(owns), new MemoryCacheEntryOptions
        {
            Size = 1,
            AbsoluteExpirationRelativeToNow = CacheTime
        });

        return owns;
    }

    /// <summary>The hash of a token, as the database keeps it.</summary>
    public static string HashToken(string token)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public void Dispose() => _cache.Dispose();

    /// <summary>A cached answer: the share, or the fact that there is none.</summary>
    private sealed record ShareAnswer(ProjectShare? Share);

    /// <summary>A cached answer: whether the tenant owns the project, or that it does not.</summary>
    private sealed record OwnsAnswer(bool Owns);
}
