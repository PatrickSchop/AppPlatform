using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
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
    private static readonly SignalTopic Game = new("game", SignalScope.Resource) { AllowAnonymous = true };
    private static readonly SignalTopic Admin = new("game-admin", SignalScope.Resource);
    private static readonly Guid TenantA = Guid.NewGuid();
    private static readonly Guid TenantB = Guid.NewGuid();
    private static readonly Guid UserA = Guid.NewGuid();
    private static readonly Guid UserB = Guid.NewGuid();
    private static readonly Guid GameA = Guid.NewGuid();
    private static readonly Guid GameB = Guid.NewGuid();

    private static ServiceProvider Host(TenancyMode mode, params SignalTopic[] topics) =>
        Host(new MemorySignalTransport(), mode, topics);

    private static ServiceProvider Host(ISignalTransport transport, TenancyMode mode, params SignalTopic[] topics) =>
        Build(transport, mode, null, topics);

    private static ServiceProvider HostWith(
        ISignalTransport transport, TenancyMode mode, Action<IServiceCollection> extra, params SignalTopic[] topics) =>
        Build(transport, mode, extra, topics);

    private static ServiceProvider Build(
        ISignalTransport transport, TenancyMode mode, Action<IServiceCollection>? extra, SignalTopic[] topics)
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
        extra?.Invoke(services);
        // An app with a resource topic has a resolver; an app without one has none.
        if (topics.Any(t => t.Scope == SignalScope.Resource))
        {
            services.AddSingleton<ResolverCalls>();
            services.AddScoped<ISignalResourceResolver>(sp => new TestResolver(sp.GetRequiredService<ResolverCalls>()));
        }
        return services.BuildServiceProvider(validateScopes: true);
    }

    private static ServiceProvider MultiHost() => Host(TenancyMode.Multi, Notes, Mine, All);

    /// <summary>An app with a resource topic and a resolver.</summary>
    private static ServiceProvider ResourceHost() => Host(TenancyMode.Multi, Notes, Mine, All, Game, Admin);

    private static async Task<(int Status, JsonElement Body)> Wait(
        ServiceProvider host,
        string query,
        Guid? tenantId,
        Guid? userId,
        CancellationToken ct = default,
        string? token = null,
        bool anonymous = false)
    {
        await using var scope = host.CreateAsyncScope();
        if (tenantId is Guid t) scope.ServiceProvider.GetRequiredService<TenantContext>().Set(userId!.Value, t, [], []);
        var http = new DefaultHttpContext();
        http.Request.QueryString = new QueryString(query);
        if (token is not null) http.Request.Headers["X-Test-Token"] = token;

        var endpoints = scope.ServiceProvider.GetRequiredService<ISignalEndpoints>();
        var result = anonymous
            ? await endpoints.WaitAnonymousAsync(http.Request, ct)
            : await endpoints.WaitAsync(http.Request, ct);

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

    [Fact]
    public async Task The_anonymous_endpoint_answers_with_the_current_version_of_a_resource()
    {
        await using var host = ResourceHost();

        var (status, body) = await Wait(host, "?topic=game:", null, null, token: "a", anonymous: true);
        Assert.Equal(200, status);
        Assert.Equal("0", body.GetProperty("topics").GetProperty("game").GetString());

        (status, _) = await Wait(host, "?topic=game:0", null, null, token: "a", anonymous: true);
        Assert.Equal(204, status);
    }

    [Fact]
    public async Task The_anonymous_endpoint_wakes_for_the_resource_the_resolver_admitted()
    {
        await using var host = ResourceHost();

        var wait = Wait(host, "?topic=game:0", null, null, token: "a", anonymous: true);
        await Raise(host, Game, SignalTarget.Resource(GameA));
        var (status, body) = await wait;
        Assert.Equal(200, status);
        Assert.Equal("game", Assert.Single(body.GetProperty("topics").EnumerateObject()).Name);

        // The other resource of the same topic is not woken.
        var other = Wait(host, "?topic=game:0", null, null, token: "b", anonymous: true);
        await Raise(host, Game, SignalTarget.Resource(GameA));
        Assert.Equal(204, (await other).Status);
    }

    [Fact]
    public async Task The_anonymous_endpoint_refuses_a_resource_the_resolver_does_not_admit()
    {
        await using var host = ResourceHost();

        var (status, body) = await Wait(host, "?topic=game:0", null, null, token: "wrong", anonymous: true);
        Assert.Equal(403, status);
        Assert.Equal("forbidden", body.GetProperty("error").GetString());
        Assert.Equal("game", Assert.Single(body.GetProperty("topics").EnumerateArray()).GetString());

        var (noToken, noTokenBody) = await Wait(host, "?topic=game:0", null, null, anonymous: true);
        var (empty, emptyBody) = await Wait(host, "?topic=game:0", null, null, token: "empty", anonymous: true);

        Assert.Equal(403, noToken);
        Assert.Equal(403, empty);
        // A refusal does not say more than a refusal.
        Assert.Equal(body.GetRawText(), noTokenBody.GetRawText());
        Assert.Equal(body.GetRawText(), emptyBody.GetRawText());
    }

    [Fact]
    public async Task A_refused_resource_is_answered_before_the_store_is_read()
    {
        await using var host = Host(new MemorySignalTransport { Down = true }, TenancyMode.Multi, Game, Admin);

        var (status, body) = await Wait(host, "?topic=game:0", null, null, token: "wrong", anonymous: true);

        Assert.Equal(403, status);
        Assert.Equal("forbidden", body.GetProperty("error").GetString());
    }

    [Theory]
    [InlineData("notes")]
    [InlineData("mine")]
    [InlineData("all")]
    [InlineData("tasks")]
    [InlineData("game-admin")]
    [InlineData("nosuch")]
    public async Task The_anonymous_endpoint_refuses_every_topic_that_is_not_an_anonymous_resource(string name)
    {
        await using var host = ResourceHost();

        var (status, body) = await Wait(host, $"?topic={name}:0", null, null, token: "a", anonymous: true);

        Assert.Equal(400, status);
        Assert.Equal("unknown_topic", body.GetProperty("error").GetString());
        Assert.Equal(name, Assert.Single(body.GetProperty("topics").EnumerateArray()).GetString());
        Assert.Equal(0, host.GetRequiredService<ResolverCalls>().Calls);
    }

    [Fact]
    public async Task The_anonymous_endpoint_names_only_the_topic_it_refuses()
    {
        await using var host = ResourceHost();

        var (status, body) = await Wait(host, "?topic=game:0&topic=notes:0", null, null, token: "a", anonymous: true);

        Assert.Equal(400, status);
        Assert.Equal("unknown_topic", body.GetProperty("error").GetString());
        Assert.Equal("notes", Assert.Single(body.GetProperty("topics").EnumerateArray()).GetString());
    }

    [Fact]
    public async Task A_tenant_in_the_context_does_not_help_an_anonymous_client()
    {
        await using var host = ResourceHost();

        var (status, body) = await Wait(host, "?topic=notes:0", TenantA, UserA, anonymous: true);

        Assert.Equal(400, status);
        Assert.Equal("unknown_topic", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task The_anonymous_endpoint_takes_at_most_five_topics()
    {
        await using var host = ResourceHost();

        var six = "?" + string.Join('&', Enumerable.Range(0, 6).Select(i => $"topic=t{i}:0"));
        var (status, body) = await Wait(host, six, null, null, token: "a", anonymous: true);
        Assert.Equal(400, status);
        Assert.Equal("invalid_topics", body.GetProperty("error").GetString());
        Assert.Contains("1 to 5", body.GetProperty("message").GetString());

        var five = "?" + string.Join('&', Enumerable.Range(0, 5).Select(i => $"topic=t{i}:0"));
        (status, body) = await Wait(host, five, null, null, token: "a", anonymous: true);
        Assert.Equal(400, status);
        Assert.Equal("unknown_topic", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task The_anonymous_endpoint_answers_404_when_signals_are_off()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<ISignalEndpoints, SignalEndpoints>();
        new SignalsServiceBuilder().BuildServices(services, new ConfigurationBuilder().Build());
        services.AddSingleton(typeof(TenancyMode), TenancyMode.None);
        services.AddSingleton<ISignalTransport>(_ => throw new InvalidOperationException("a table was opened"));
        await using var host = services.BuildServiceProvider(validateScopes: true);

        var (status, body) = await Wait(host, "?topic=game:0", null, null, token: "a", anonymous: true);

        Assert.Equal(404, status);
        Assert.Equal("signals_disabled", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task A_resolver_that_throws_answers_500_without_a_body()
    {
        await using var host = ResourceHost();

        var (status, body) = await Wait(host, "?topic=game:0", null, null, token: "boom", anonymous: true);

        Assert.Equal(500, status);
        Assert.Equal(JsonValueKind.Undefined, body.ValueKind);
        Assert.Equal(0, host.GetRequiredService<SignalHub>().WaiterCount);
    }

    [Fact]
    public async Task The_anonymous_endpoint_reads_no_membership_and_no_database()
    {
        await using var host = HostWith(
            new MemorySignalTransport(),
            TenancyMode.Multi,
            services =>
            {
                services.AddSingleton<ITenantDirectory>(_ => throw new InvalidOperationException("a directory was read"));
                services.AddScoped<DbContext>(_ => throw new InvalidOperationException("a database was read"));
            },
            Game);

        var (status, body) = await Wait(host, "?topic=game:", null, null, token: "a", anonymous: true);

        Assert.Equal(200, status);
        Assert.Equal("0", body.GetProperty("topics").GetProperty("game").GetString());
    }

    [Fact]
    public async Task A_signed_in_client_waits_for_a_resource_too()
    {
        await using var host = ResourceHost();

        var wait = Wait(host, "?topic=game:0&topic=notes:0", TenantA, UserA, token: "a");
        await Raise(host, Game, SignalTarget.Resource(GameA));

        var (status, body) = await wait;
        Assert.Equal(200, status);
        Assert.Equal("game", Assert.Single(body.GetProperty("topics").EnumerateObject()).Name);
    }

    [Fact]
    public async Task A_signed_in_client_may_wait_for_a_resource_that_is_not_anonymous()
    {
        await using var host = ResourceHost();

        var (status, body) = await Wait(host, "?topic=game-admin:", TenantA, UserA, token: "a");

        Assert.Equal(200, status);
        Assert.Equal("0", body.GetProperty("topics").GetProperty("game-admin").GetString());
    }

    [Fact]
    public async Task A_refused_resource_is_named_and_the_resolver_answers_for_every_topic()
    {
        await using var host = ResourceHost();

        var (status, body) = await Wait(host, "?topic=game:0&topic=game-admin:0&topic=notes:0", TenantA, UserA, token: "wrong");

        Assert.Equal(403, status);
        Assert.Equal("forbidden", body.GetProperty("error").GetString());
        Assert.Equal(
            new[] { "game", "game-admin" },
            body.GetProperty("topics").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal(2, host.GetRequiredService<ResolverCalls>().Calls);
    }

    [Fact]
    public async Task A_tenant_topic_without_a_tenant_is_refused_before_the_resolver_is_asked()
    {
        await using var host = ResourceHost();

        var (status, body) = await Wait(host, "?topic=notes:0&topic=game:0", null, null, token: "a");

        Assert.Equal(403, status);
        Assert.Equal("forbidden", body.GetProperty("error").GetString());
        Assert.False(body.TryGetProperty("topics", out _));
        Assert.Equal(0, host.GetRequiredService<ResolverCalls>().Calls);
    }

    /// <summary>How many times the resolver was asked. Shared by the scopes of one host.</summary>
    private sealed class ResolverCalls
    {
        public int Calls { get; set; }
    }

    /// <summary>
    /// Admits the game of the token in the request: "a" is the first game, "b" the second, "empty" none
    /// at all, "boom" fails. The admin topic admits only the first game.
    /// </summary>
    private sealed class TestResolver(ResolverCalls calls) : ISignalResourceResolver
    {
        public Task<Guid?> ResolveAsync(HttpRequest request, SignalTopic topic, CancellationToken ct)
        {
            calls.Calls++;
            var token = request.Headers["X-Test-Token"].ToString();
            if (token == "boom")
            {
                throw new InvalidOperationException("the resolver failed");
            }
            if (topic.Name == Admin.Name)
            {
                return Task.FromResult<Guid?>(token == "a" ? GameA : null);
            }
            Guid? resource = token switch
            {
                "a" => GameA,
                "b" => GameB,
                "empty" => Guid.Empty,
                _ => null
            };
            return Task.FromResult(resource);
        }
    }
}
