using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Text;
using System.Text.Json;
using NSubstitute;
using PS.AppPlatform.Data;
using PS.AppPlatform.Endpoints;
using PS.AppPlatform.Hosting;
using PS.AppPlatform.Tasks;
using Xunit;

namespace PS.AppPlatform.Tests;

public class ErrorContractTests
{
    private static BackgroundTaskEndpoints MakeTaskEndpoint(ITaskHandlerRegistry? registry = null)
    {
        var taskService = Substitute.For<IBackgroundTaskService>();
        var executionManager = Substitute.For<ITaskExecutionManager>();
        var handlerRegistry = registry ?? Substitute.For<ITaskHandlerRegistry>();
        var dbContextFactory = Substitute.For<IDbContextFactory<PlatformDbContext>>();
        var config = new ConfigurationBuilder().Build();
        var logger = Substitute.For<ILogger<BackgroundTaskEndpoints>>();
        return new BackgroundTaskEndpoints(taskService, executionManager, handlerRegistry, dbContextFactory, config, logger);
    }

    [Fact]
    public async Task GetByIdAsync_nonGuid_returns_invalid_task_id()
    {
        var endpoint = MakeTaskEndpoint();
        var result = (BadRequestObjectResult)await endpoint.GetByIdAsync(new DefaultHttpContext().Request, "not-a-guid");
        var json = JsonSerializer.Serialize(result.Value);
        Assert.Contains("\"error\":\"invalid_task_id\"", json);
    }

    [Fact]
    public async Task CreateAsync_malformedBody_returns_invalid_body()
    {
        var endpoint = MakeTaskEndpoint();
        var ctx = new DefaultHttpContext();
        ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes("{"));
        var result = (BadRequestObjectResult)await endpoint.CreateAsync(ctx.Request);
        var json = JsonSerializer.Serialize(result.Value);
        Assert.Contains("\"error\":\"invalid_body\"", json);
    }

    [Fact]
    public async Task CreateAsync_unknownTaskType_returns_code_without_echoing_type()
    {
        var registry = Substitute.For<ITaskHandlerRegistry>();
        registry.IsRegistered("nope").Returns(false);
        var endpoint = MakeTaskEndpoint(registry);
        var ctx = new DefaultHttpContext();
        ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes("{\"taskType\":\"nope\"}"));
        var result = (BadRequestObjectResult)await endpoint.CreateAsync(ctx.Request);
        var json = JsonSerializer.Serialize(result.Value);
        Assert.Contains("\"error\":\"unknown_task_type\"", json);
        Assert.DoesNotContain("nope", json);
    }

    [Fact]
    public async Task DatabaseEndpoints_migrationThrows_does_not_leak_exception_text()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["database:apiMigration:enable"] = "true" })
            .Build();
        var migrator = Substitute.For<IDatabaseMigrator>();
        migrator.InitializeDatabaseAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MigrationResult>(new InvalidOperationException("Server=secret-host;Password=x")));
        var logger = Substitute.For<ILogger<DatabaseEndpoints>>();
        var endpoint = new DatabaseEndpoints(logger, config, migrator);

        var result = (ObjectResult)await endpoint.InitializeAsync(new DefaultHttpContext().Request);
        Assert.Equal(500, result.StatusCode);
        var json = JsonSerializer.Serialize(result.Value);
        Assert.Contains("\"error\":\"migration_failed\"", json);
        Assert.DoesNotContain("secret-host", json);
    }

    [Fact]
    public async Task DatabaseEndpoints_migrationResultFailure_does_not_leak_message()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["database:apiMigration:enable"] = "true" })
            .Build();
        var migrator = Substitute.For<IDatabaseMigrator>();
        migrator.InitializeDatabaseAsync(Arg.Any<CancellationToken>())
            .Returns(new MigrationResult { Success = false, Message = "Error applying 101_x.sql: Server=secret-host" });
        var logger = Substitute.For<ILogger<DatabaseEndpoints>>();
        var endpoint = new DatabaseEndpoints(logger, config, migrator);

        var result = (ObjectResult)await endpoint.InitializeAsync(new DefaultHttpContext().Request);
        Assert.Equal(500, result.StatusCode);
        var json = JsonSerializer.Serialize(result.Value);
        Assert.DoesNotContain("secret-host", json);
    }

    [Fact]
    public async Task HealthEndpoints_environmentTypeThrows_does_not_leak_exception_text()
    {
        var config = new ConfigurationBuilder().Build();
        var logger = Substitute.For<ILogger<HealthEndpoints>>();
        var hostingEnv = Substitute.For<IHostingEnvironment>();
        hostingEnv.EnvironmentType.Returns(_ => throw new Exception("secret-host"));
        var endpoint = new HealthEndpoints(logger, config, hostingEnv);

        var result = (ObjectResult)await endpoint.GetHealthAsync(new DefaultHttpContext().Request);
        Assert.Equal(500, result.StatusCode);
        var json = JsonSerializer.Serialize(result.Value);
        Assert.DoesNotContain("secret-host", json);
    }

    [Fact]
    public void PlatformErrors_Body_serializes_correctly()
    {
        Assert.Equal("{\"error\":\"x\"}", JsonSerializer.Serialize(PlatformErrors.Body("x")));
        Assert.Equal("{\"error\":\"x\",\"message\":\"y\"}", JsonSerializer.Serialize(PlatformErrors.Body("x", "y")));
    }
}
