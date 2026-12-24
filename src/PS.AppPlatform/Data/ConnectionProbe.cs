using Microsoft.Data.SqlClient;

namespace PS.AppPlatform.Data;

/// <summary>Result of one attempt to open a connection to the app's database.</summary>
/// <param name="Available">The connection opened.</param>
/// <param name="Transient">It did not open, for a reason that goes away by itself (a paused serverless
/// database resuming, a failover). Only then is a retry worthwhile.</param>
/// <param name="Reason">Why it did not open. For console output and logs only: it can contain server
/// names, so it must never be returned in an HTTP response.</param>
public sealed record ConnectionProbe(bool Available, bool Transient, string? Reason)
{
    public static ConnectionProbe Ok { get; } = new(true, false, null);
}

/// <summary>Decides whether a failed connection is worth retrying.</summary>
public static class ConnectionProbeClassifier
{
    /// <summary>
    /// SQL error numbers that mean "temporarily unavailable":
    /// 40613 database not currently available (a paused serverless database while it resumes),
    /// 40197 service error processing the request, 40501 service busy,
    /// 49918/49919/49920 not enough resources / too many operations,
    /// -2 client-side timeout.
    /// 4060 (cannot open database) is deliberately absent: a wrong database name produces it too.
    /// </summary>
    public static IReadOnlySet<int> TransientErrorNumbers { get; } =
        new HashSet<int> { 40613, 40197, 40501, 49918, 49919, 49920, -2 };

    public static ConnectionProbe Classify(Exception exception)
    {
        for (Exception? e = exception; e != null; e = e.InnerException)
        {
            if (e is SqlException sql)
            {
                var numbers = sql.Errors.Cast<SqlError>().Select(x => x.Number).ToList();
                return Classify(numbers, sql.Message);
            }

            if (e is TimeoutException or OperationCanceledException)
            {
                return new ConnectionProbe(false, true, e.Message);
            }
        }

        return new ConnectionProbe(false, false, exception.Message);
    }

    /// <summary>Separate from the exception overload so it can be tested without a SqlException.</summary>
    public static ConnectionProbe Classify(IReadOnlyCollection<int> errorNumbers, string message) =>
        new(false, errorNumbers.Any(TransientErrorNumbers.Contains), message);
}
