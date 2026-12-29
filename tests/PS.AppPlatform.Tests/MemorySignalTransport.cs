using System.Collections.Concurrent;
using PS.AppPlatform.Signals;

namespace PS.AppPlatform.Tests;

/// <summary>Stands in for the storage table, so that most signal tests need no Azurite. Can be made to fail.</summary>
internal sealed class MemorySignalTransport : ISignalTransport
{
    private readonly ConcurrentDictionary<SignalKey, string> _versions = new();
    private volatile string? _marker;

    public volatile bool Down;

    /// <summary>When set, answers the polls' read of the change marker, so that a test decides when and how it ends.</summary>
    public Func<Task<string?>>? MarkerRead { get; set; }

    public Task PublishAsync(SignalKey key, string version, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        FailWhenDown();
        _versions[key] = version;
        _marker = version;
        return Task.CompletedTask;
    }

    public Task<string?> ReadChangeMarkerAsync(CancellationToken ct)
    {
        FailWhenDown();
        return MarkerRead?.Invoke() ?? Task.FromResult(_marker);
    }

    public Task<IReadOnlyDictionary<SignalKey, string>> ReadVersionsAsync(
        IReadOnlyCollection<SignalKey> keys, CancellationToken ct)
    {
        FailWhenDown();
        return Task.FromResult<IReadOnlyDictionary<SignalKey, string>>(
            keys.Distinct().ToDictionary(k => k, k => _versions.GetValueOrDefault(k, ISignalTransport.NeverRaised)));
    }

    private void FailWhenDown()
    {
        if (Down) throw new IOException("down");
    }
}
