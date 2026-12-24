using Microsoft.Extensions.DependencyInjection;
using PS.AppPlatform.Data;

namespace PS.AppPlatform.Hosting;

/// <summary>The --migrate command, migrating the database to the latest schema.</summary>
public sealed class MigrateCommand : IPlatformCommand
{
    /// <summary>Exit code: the migrations ran and failed (script error, convention violation).</summary>
    public const int MigrationFailedExitCode = 1;

    /// <summary>
    /// Exit code: the first connection to the database failed, before any migration ran. A serverless
    /// database that was paused answers this way while it resumes, so the caller may retry. It is the
    /// only exit code that is safe to retry blindly; nothing was changed.
    /// </summary>
    public const int DatabaseUnavailableExitCode = 3;

    public string Name => "migrate";

    public async Task<int> RunAsync(PlatformCommandArgs args, IServiceProvider services, CancellationToken ct)
    {
        var migrator = services.GetRequiredService<IDatabaseMigrator>();

        // The attempt that wakes a paused database. Kept apart from the migration so that only
        // this failure gets its own exit code; anything after a connection was made is a real error.
        if (!await migrator.CanConnectAsync(ct))
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("Database unavailable: could not connect (it may be resuming from a pause, or may not exist).");
            Console.ResetColor();
            return DatabaseUnavailableExitCode;
        }

        var result = await migrator.InitializeDatabaseAsync(ct);

        if (!result.Success)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"Migration failed: {result.Message}");
            if (!string.IsNullOrEmpty(result.Error))
            {
                Console.WriteLine($"Error: {result.Error}");
            }

            Console.ResetColor();
            return MigrationFailedExitCode;
        }

        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine($"Migration successful: {result.Message}");
        if (result.AppliedMigrations.Count > 0)
        {
            Console.WriteLine("Applied migrations:");
            foreach (var migration in result.AppliedMigrations)
            {
                Console.WriteLine($"  - {migration}");
            }
        }

        Console.ResetColor();

        var violations = await migrator.ValidateTenancyConventionsAsync(ct);
        if (violations.Count > 0)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine("\nTenancy convention violations:");
            foreach (var violation in violations)
            {
                Console.WriteLine($"  - {violation}");
            }

            Console.ResetColor();
            return MigrationFailedExitCode;
        }

        var steps = services.GetServices<IPostMigrationStep>();
        foreach (var step in steps)
        {
            var exitCode = await step.RunAsync(services, ct);
            if (exitCode != 0)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"Post-migration step {step.GetType().Name} failed with exit code {exitCode}.");
                Console.ResetColor();
                // Never leak the retryable code: by now the database was reached.
                return exitCode == DatabaseUnavailableExitCode ? MigrationFailedExitCode : exitCode;
            }
        }

        return 0;
    }
}
