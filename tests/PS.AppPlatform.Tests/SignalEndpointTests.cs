using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PS.AppPlatform.Endpoints;
using PS.AppPlatform.Signals;
using PS.AppPlatform.Tenancy;
using Xunit;

namespace PS.AppPlatform.Tests;

public class SignalEndpointTests
{
    private static readonly SignalTopic Notes = new("notes", SignalScope.Tenant);
    private static readonly SignalTopic Mine = new("mine", SignalScope.User);
    private static readonly SignalTopic All = new("all", SignalScope.App);
    private static readonly Guid TenantA = Guid.NewGuid();
    private static readonly Guid TenantB = Guid.NewGuid();
    private static readonly Guid UserA = Guid.NewGuid();
    private static readonly Guid UserB = Guid.NewGuid();

    private static ServiceProvider Host(TenancyMode mode, params SignalTopic[] topics) =>
        Host(new MemorySignalTransport(), mode, topics);

    private static ServiceProvider Host(ISignalTransport transport, TenancyMode mode, params SignalTopic[] topics)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(typeof(TenancyMode), mode);
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddScoped<ISignalEndpoints, SignalEndpoints>();
        new SignalsServiceBuilder().BuildServices(services, new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DEV_ENVIRONMENT"] = "development",
                ["signals:enabled"] = "true",
                ["signals:connectionString"] = "UseDevelopmentStorage=true",
                ["signals:waitSeconds"] = "1"
            }).Build());
        services.AddSingleton(transport);
        foreach (var topic in topics) services.AddSignalTopic(topic);
        return services.BuildServiceProvider(validateScopes: true);
    }

    private static ServiceProvider MultiHost() => Host(TenancyMode.Multi, Notes, Mine, All);

    private static async Task<(int Status, JsonElement Body)> Wait(
        ServiceProvider host, string query, Guid? tenantId, Guid? userId, CancellationToken ct = default)
    {
        await using var scope = host.CreateAsyncScope();
        if (tenantId is Guid t) scope.ServiceProvider.GetRequiredService<TenantContext>().Set(userId!.Value, t, [], []);
        var http = new DefaultHttpContext();
        http.Request.QueryString = new QueryString(query);

        var result = await scope.ServiceProvider.GetRequiredService<ISignalEndpoints>().WaitAsync(http.Request, ct);

        Assert.Equal("no-store", http.Response.Headers.CacheControl.ToString());
        return result switch
        {
            ObjectResult o => (o.StatusCode ?? 200, JsonSerializer.SerializeToElement(o.Value)),
            StatusCodeResult s => (s.StatusCode, default),
            _ => throw new InvalidOperationException(result.GetType().Name)
        };
    }

    private static async Task Raise(ServiceProvider host, SignalTopic topic, SignalTarget target)
    {
        await using var scope = host.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ISignalPublisher>().RaiseAsync(topic, target);
    }

    [Fact]
    public async Task First_wait_answers_at_once_with_the_current_version_and_the_next_one_waits()
    {
        await using var host = MultiHost();

        var (status, body) = await Wait(host, "?topic=notes:&topic=all", TenantA, UserA);
        Assert.Equal(200, status);
        Assert.Equal("0", body.GetProperty("topics").GetProperty("notes").GetString());
        Assert.Equal("0", body.GetProperty("topics").GetProperty("all").GetString());

        (status, _) = await Wait(host, "?topic=notes:0&topic=all:0", TenantA, UserA);
        Assert.Equal(204, status);
    }

    [Fact]
    public async Task A_change_answers_with_the_changed_topic_only()
    {
        await using var host = MultiHost();
        var wait = Wait(host, "?topic=notes:0&topic=all:0", TenantA, UserA);

        await Raise(host, Notes, SignalTarget.Tenant(TenantA));

        var (status, body) = await wait;
        Assert.Equal(200, status);
        Assert.Equal("notes", Assert.Single(body.GetProperty("topics").EnumerateObject()).Name);
    }

    [Fact]
    public async Task A_client_never_hears_another_tenant()
    {
        await using var host = MultiHost();
        var wait = Wait(host, "?topic=notes:0", TenantB, UserB);
        await Raise(host, Notes, SignalTarget.Tenant(TenantA));
        Assert.Equal(204, (await wait).Status);
    }

    [Fact]
    public async Task A_client_never_hears_another_user_of_the_same_tenant()
    {
        await using var host = MultiHost();
        var wait = Wait(host, "?topic=mine:0", TenantA, UserB);
        await Raise(host, Mine, SignalTarget.User(UserA));
        Assert.Equal(204, (await wait).Status);
    }

    [Theory]
    [InlineData("?topic=notes:0&tenant={0}")]
    [InlineData("?topic=notes:0&tenantId={0}&partition=tenant-{0}")]
    public async Task A_tenant_in_the_query_changes_nothing(string query)
    {
        await using var host = MultiHost();
        var wait = Wait(host, string.Format(query, TenantA.ToString("N")), TenantB, UserB);
        await Raise(host, Notes, SignalTarget.Tenant(TenantA));
        Assert.Equal(204, (await wait).Status);
    }

    [Fact]
    public async Task Unknown_topic_is_refused_and_named()
    {
        await using var host = MultiHost();
        var (status, body) = await Wait(host, "?topic=notes:0&topic=secret:0", TenantA, UserA);
        Assert.Equal(400, status);
        Assert.Equal("unknown_topic", body.GetProperty("error").GetString());
        Assert.Equal("secret", Assert.Single(body.GetProperty("topics").EnumerateArray()).GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("?topic=")]
    [InlineData("?topic=tenant-1/notes:0")]
    [InlineData("?topic=notes:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public async Task Malformed_topics_are_refused(string query)
    {
        await using var host = MultiHost();
        var (status, body) = await Wait(host, query, TenantA, UserA);
        Assert.Equal(400, status);
        Assert.Equal("invalid_topics", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task More_than_20_topics_are_refused()
    {
        await using var host = MultiHost();
        var query = "?" + string.Join('&', Enumerable.Range(0, 21).Select(i => $"topic=t{i}:0"));
        Assert.Equal(400, (await Wait(host, query, TenantA, UserA)).Status);
    }

    [Fact]
    public async Task Tenant_topic_without_a_resolved_tenant_is_forbidden()
    {
        await using var host = MultiHost();
        Assert.Equal(403, (await Wait(host, "?topic=notes:0", null, null)).Status);
    }

    [Fact]
    public async Task Without_tenancy_a_tenant_topic_works_app_wide()
    {
        await using var host = Host(TenancyMode.None, Notes);
        Assert.Equal(200, (await Wait(host, "?topic=notes:", null, null)).Status);
    }

    [Fact]
    public async Task A_client_that_leaves_ends_its_wait()
    {
        await using var host = MultiHost();
        using var cts = new CancellationTokenSource(100);
        Assert.Equal(204, (await Wait(host, "?topic=notes:0", TenantA, UserA, cts.Token)).Status);
        Assert.Equal(0, host.GetRequiredService<SignalHub>().WaiterCount);
    }

    [Fact]
    public async Task Unreachable_store_answers_503()
    {
        await using var host = Host(new MemorySignalTransport { Down = true }, TenancyMode.Multi, Notes);
        var (status, body) = await Wait(host, "?topic=notes:0", TenantA, UserA);
        Assert.Equal(503, status);
        Assert.Equal("signals_unavailable", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Off_answers_404_and_opens_no_table()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<ISignalEndpoints, SignalEndpoints>();
        new SignalsServiceBuilder().BuildServices(services, new ConfigurationBuilder().Build());
        services.AddSingleton(typeof(TenancyMode), TenancyMode.None);
        services.AddSingleton<ISignalTransport>(_ => throw new InvalidOperationException("a table was opened"));
        await using var host = services.BuildServiceProvider(validateScopes: true);

        var (status, body) = await Wait(host, "?topic=notes:0", null, null);

        Assert.Equal(404, status);
        Assert.Equal("signals_disabled", body.GetProperty("error").GetString());
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("false", false)]
    [InlineData("true", true)]
    public async Task Configuration_tells_the_client_whether_signals_are_on(string? setting, bool expected)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["signals:enabled"] = setting,
            ["signals:tableServiceUri"] = "https://x.table.core.windows.net",
            ["webApp:signals"] = "reserved, so overwritten"
        }).Build();
        var endpoints = new ConfigurationEndpoints(
            NullLogger<ConfigurationEndpoints>.Instance, configuration, TenancyMode.None, Options.Create(new TenancyOptions()));

        var result = await endpoints.GetWebAppConfigurationAsync(new DefaultHttpContext().Request);

        var signals = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(result).Value).GetProperty("signals");
        Assert.Equal(expected, signals.GetProperty("enabled").GetBoolean());
        Assert.Single(signals.EnumerateObject()); // the storage address stays private
    }
}
