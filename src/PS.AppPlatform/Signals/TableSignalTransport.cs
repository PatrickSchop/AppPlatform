using Azure;
using Azure.Core;
using Azure.Data.Tables;
using Microsoft.Extensions.Options;
using PS.AppPlatform.Hosting;

namespace PS.AppPlatform.Signals;

/// <summary>
/// Versions in one Azure Storage table: a row per scoped topic, plus one app-wide row that changes with
/// every signal. Reading that one row tells an instance whether it has to look at any topic.
/// </summary>
internal sealed class TableSignalTransport : ISignalTransport
{
    private const string VersionColumn = "Version";
    private static readonly SignalKey ChangeMarker = new("marker", "changed");
    private static readonly string[] Columns = [VersionColumn];

    private readonly TableClient _table;

    public TableSignalTransport(IOptions<SignalOptions> options, IServiceProvider services)
    {
        var o = options.Value;
        var clientOptions = new TableClientOptions();
        // Four reads a second: one telemetry item or log line per read would cost more than the reads.
        clientOptions.Diagnostics.IsDistributedTracingEnabled = false;
        clientOptions.Diagnostics.IsLoggingEnabled = false;
        clientOptions.Retry.Mode = RetryMode.Fixed;
        clientOptions.Retry.MaxRetries = 1;
        clientOptions.Retry.Delay = TimeSpan.FromMilliseconds(100);
        clientOptions.Retry.NetworkTimeout = TimeSpan.FromSeconds(5);

        // The identity provider is resolved only here: local development uses the connection string
        // and needs no Azure sign-in.
        var service = !string.IsNullOrEmpty(o.TableServiceUri)
            ? new TableServiceClient(
                new Uri(o.TableServiceUri),
                ((IAzureIdentityProvider)services.GetService(typeof(IAzureIdentityProvider))!).Credential,
                clientOptions)
            : new TableServiceClient(o.ConnectionString, clientOptions);
        _table = service.GetTableClient(o.TableName);
    }

    public async Task PublishAsync(SignalKey key, string version, CancellationToken ct)
    {
        // This order matters. A reader that sees the marker change must find the new topic version.
        await WriteAsync(key, version, ct);
        await WriteAsync(ChangeMarker, version, ct);
    }

    public Task<string?> ReadChangeMarkerAsync(CancellationToken ct) => ReadAsync(ChangeMarker, ct);

    public async Task<IReadOnlyDictionary<SignalKey, string>> ReadVersionsAsync(
        IReadOnlyCollection<SignalKey> keys, CancellationToken ct)
    {
        var rows = await Task.WhenAll(keys.Distinct().Select(async key => (key, version: await ReadAsync(key, ct))));
        return rows.ToDictionary(r => r.key, r => r.version ?? ISignalTransport.NeverRaised);
    }

    private async Task<string?> ReadAsync(SignalKey key, CancellationToken ct)
    {
        try
        {
            var row = await _table.GetEntityIfExistsAsync<TableEntity>(key.Partition, key.Topic, Columns, ct);
            return row.HasValue ? row.Value!.GetString(VersionColumn) : null;
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null; // the table does not exist until the first signal
        }
    }

    private async Task WriteAsync(SignalKey key, string version, CancellationToken ct)
    {
        var row = new TableEntity(key.Partition, key.Topic) { [VersionColumn] = version };
        try
        {
            await _table.UpsertEntityAsync(row, TableUpdateMode.Replace, ct);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            await _table.CreateIfNotExistsAsync(ct);
            await _table.UpsertEntityAsync(row, TableUpdateMode.Replace, ct);
        }
    }
}
