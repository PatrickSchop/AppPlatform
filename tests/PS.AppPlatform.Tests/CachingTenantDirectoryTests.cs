using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PS.AppPlatform.Tenancy;
using Xunit;

namespace PS.AppPlatform.Tests;

public class CachingTenantDirectoryTests
{
    private sealed class FakeTenantDirectory : ITenantDirectory
    {
        public int CallCount { get; private set; }
        public Func<IdentityKey, CancellationToken, Task<UserMemberships?>>? Handler { get; set; }
        public bool ShouldThrow { get; set; }
        public SemaphoreSlim? BlockUntil { get; set; }

        public async Task<UserMemberships?> GetMembershipsAsync(IdentityKey identity, CancellationToken ct)
        {
            if (BlockUntil != null)
                await BlockUntil.WaitAsync(ct);

            CallCount++;

            if (ShouldThrow)
                throw new TenantDirectoryUnavailableException("Service unavailable");

            if (Handler != null)
                return await Handler(identity, ct);

            return null;
        }
    }

    private static TenancyOptions CreateOptions(
        TimeSpan? cacheDuration = null,
        TimeSpan? nullCacheDuration = null,
        TimeSpan? staleIfError = null)
    {
        return new TenancyOptions
        {
            CacheDuration = cacheDuration ?? TimeSpan.FromMinutes(5),
            NullCacheDuration = nullCacheDuration ?? TimeSpan.FromMinutes(1),
            StaleIfError = staleIfError ?? TimeSpan.FromHours(1)
        };
    }

    [Fact]
    public async Task GetMembershipsAsync_CacheHit_WithinWindow_CallsInnerOnce()
    {
        var result = new UserMemberships(Guid.NewGuid(), "Test", []);
        var inner = new FakeTenantDirectory { Handler = (_, _) => Task.FromResult<UserMemberships?>(result) };
        var logger = NullLogger<CachingTenantDirectory>.Instance;
        var cache = new CachingTenantDirectory(inner, Options.Create(CreateOptions()), logger);
        var identity = new IdentityKey("oid1", "tid1");

        var r1 = await cache.GetMembershipsAsync(identity, default);
        var r2 = await cache.GetMembershipsAsync(identity, default);

        Assert.Equal(1, inner.CallCount);
    }

    [Fact]
    public async Task GetMembershipsAsync_NullCached_ForShorterPeriod()
    {
        var inner = new FakeTenantDirectory { Handler = (_, _) => Task.FromResult<UserMemberships?>(null) };
        var logger = NullLogger<CachingTenantDirectory>.Instance;
        var options = CreateOptions(
            cacheDuration: TimeSpan.FromMinutes(5),
            nullCacheDuration: TimeSpan.FromSeconds(1));
        var cache = new CachingTenantDirectory(inner, Options.Create(options), logger);
        var identity = new IdentityKey("oid1", "tid1");

        var r1 = await cache.GetMembershipsAsync(identity, default);
        Assert.Null(r1);
        Assert.Equal(1, inner.CallCount);
    }

    [Fact]
    public async Task GetMembershipsAsync_ConcurrentMisses_CoalescedToOneInnerCall()
    {
        var inner = new FakeTenantDirectory
        {
            BlockUntil = new SemaphoreSlim(0),
            Handler = (_, _) => Task.FromResult<UserMemberships?>(new UserMemberships(Guid.NewGuid(), "Test", []))
        };
        var logger = NullLogger<CachingTenantDirectory>.Instance;
        var cache = new CachingTenantDirectory(inner, Options.Create(CreateOptions()), logger);
        var identity = new IdentityKey("oid1", "tid1");

        var t1 = cache.GetMembershipsAsync(identity, default);
        var t2 = cache.GetMembershipsAsync(identity, default);

        await Task.Delay(10);
        inner.BlockUntil!.Release();
        await Task.WhenAll(t1, t2);

        Assert.Equal(1, inner.CallCount);
    }

    [Fact]
    public async Task GetMembershipsAsync_FreshMissWithThrow_Rethrows()
    {
        var inner = new FakeTenantDirectory { ShouldThrow = true };
        var logger = NullLogger<CachingTenantDirectory>.Instance;
        var cache = new CachingTenantDirectory(inner, Options.Create(CreateOptions()), logger);
        var identity = new IdentityKey("oid1", "tid1");

        await Assert.ThrowsAsync<TenantDirectoryUnavailableException>(
            () => cache.GetMembershipsAsync(identity, default));
    }

    [Fact]
    public async Task GetMembershipsAsync_FailedLazyEvicted_NextCallRetries()
    {
        var inner = new FakeTenantDirectory { ShouldThrow = true };
        var logger = NullLogger<CachingTenantDirectory>.Instance;
        var cache = new CachingTenantDirectory(inner, Options.Create(CreateOptions()), logger);
        var identity = new IdentityKey("oid1", "tid1");

        await Assert.ThrowsAsync<TenantDirectoryUnavailableException>(
            () => cache.GetMembershipsAsync(identity, default));

        inner.ShouldThrow = false;
        inner.Handler = (_, _) => Task.FromResult<UserMemberships?>(new UserMemberships(Guid.NewGuid(), "Test", []));

        var r2 = await cache.GetMembershipsAsync(identity, default);
        Assert.NotNull(r2);
        Assert.Equal(2, inner.CallCount);
    }

    [Fact]
    public async Task GetMembershipsAsync_ManyDistinctIdentities_CacheSizeBounded()
    {
        var inner = new FakeTenantDirectory
        {
            Handler = (_, _) => Task.FromResult<UserMemberships?>(new UserMemberships(Guid.NewGuid(), "Test", []))
        };
        var logger = NullLogger<CachingTenantDirectory>.Instance;
        // Very short cache duration so all entries expire during the sleep below.
        var options = CreateOptions(cacheDuration: TimeSpan.FromMilliseconds(1));
        var cache = new CachingTenantDirectory(inner, Options.Create(options), logger);

        // Override the production bound (10_000) with a small value so the bound is actually exercised.
        var boundField = typeof(CachingTenantDirectory).GetField(
            "_maxCacheSize",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.NotNull(boundField);
        boundField!.SetValue(cache, 50);

        // Make 200 distinct identities (200 > 50, so the eviction path is exercised).
        for (int i = 0; i < 200; i++)
        {
            await cache.GetMembershipsAsync(
                new IdentityKey($"oid-{i:D3}", $"tid-{i:D3}"),
                default);
        }

        // Wait so all 200 entries exceed their 1 ms cache duration.
        await Task.Delay(10);

        // One more distinct identity triggers the sweep before the GetOrAdd.
        await cache.GetMembershipsAsync(new IdentityKey("oid-trigger", "tid-trigger"), default);

        var cacheField = typeof(CachingTenantDirectory).GetField(
            "_cache",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var dict = (System.Collections.ICollection)cacheField!.GetValue(cache)!;

        Assert.True(
            dict.Count <= 50,
            $"Cache size {dict.Count} exceeds bound 50; cache eviction did not run.");
    }
}
