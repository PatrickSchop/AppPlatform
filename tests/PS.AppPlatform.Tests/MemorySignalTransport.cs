using System.Collections.Concurrent;
using PS.AppPlatform.Signals;

namespace PS.AppPlatform.Tests;

/// <summary>Stands in for the storage table, so that most signal tests need no Azurite. Can be made to fail.</summary>
internal sealed class MemorySignalTransport : ISignalTransport
{
    private readonly ConcurrentDictionary<SignalKey, string> _versions = new();
    private volatile string? _marker;

    public volatile bool Down;

    public Task PublishAsync(SignalKey key, string version, CancellationToken ct)
    {
        FailWhenDown();
        _versions[key] = version;
        _marker = version;
        return Task.CompletedTask;
    }

    public Task<string?> ReadChangeMarkerAsync(CancellationToken ct)
    {
        FailWhenDown();
        return Task.FromResult(_marker);
    }

    public Task<IReadOnlyDictionary<SignalKey, string>> ReadVersionsAsync(
        IReadOnlyCollection<SignalKey> keys, CancellationToken ct)
    {
        FailWhenDown();
        return Task.FromResult<IReadOnlyDictionary<SignalKey, string>>(
            keys.Distinct().ToDictionary(k => k, k => _versions.GetValueOrDefault(k, SignalHub.NeverRaised)));
    }

    private void FailWhenDown()
    {
        if (Down) throw new IOException("down");
    }
}
