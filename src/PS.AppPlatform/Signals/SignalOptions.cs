namespace PS.AppPlatform.Signals;

/// <summary>The "signals" configuration section. Off unless the app turns it on, and then storage is required.</summary>
public sealed class SignalOptions
{
    public const string SectionName = "signals";

    /// <summary>Whether this app uses signals. When false, the other settings are ignored.</summary>
    public bool Enabled { get; set; }

    /// <summary>For example https://myappstorage.table.core.windows.net. Read with the app's identity.</summary>
    public string? TableServiceUri { get; set; }

    /// <summary>Local development only: "UseDevelopmentStorage=true" for Azurite.</summary>
    public string? ConnectionString { get; set; }

    public string TableName { get; set; } = "signals";

    /// <summary>How often an instance with a waiting client looks for signals from other instances.</summary>
    public int PollIntervalMs { get; set; } = 250;

    /// <summary>How long one request waits before it answers "nothing changed".</summary>
    public int WaitSeconds { get; set; } = 30;

    internal static IEnumerable<string> Validate(SignalOptions o, bool isDevelopment)
    {
        if (!o.Enabled)
            yield break;
        if (string.IsNullOrEmpty(o.TableServiceUri) && string.IsNullOrEmpty(o.ConnectionString))
            yield return "signals:enabled is true, so signals:tableServiceUri is required (in development: signals:connectionString).";
        if (!string.IsNullOrEmpty(o.TableServiceUri)
            && !(Uri.TryCreate(o.TableServiceUri, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps))
            yield return "tableServiceUri must be an absolute https URL.";
        if (!string.IsNullOrEmpty(o.ConnectionString) && !isDevelopment)
            yield return "connectionString is for local development only; use tableServiceUri with the app's identity.";
        if (!string.IsNullOrEmpty(o.ConnectionString) && !string.IsNullOrEmpty(o.TableServiceUri))
            yield return "set tableServiceUri or connectionString, not both.";
        if (string.IsNullOrWhiteSpace(o.TableName))
            yield return "tableName is required.";
        if (o.PollIntervalMs is < 50 or > 10_000)
            yield return "pollIntervalMs must be between 50 and 10000.";
        if (o.WaitSeconds is < 1 or > 60)
            yield return "waitSeconds must be between 1 and 60.";
    }
}
