namespace PS.AppPlatform.Signals;

/// <summary>
/// Where versions are kept, so that every instance of the app sees them. A singleton: implementations
/// must not use services that belong to one request.
/// </summary>
public interface ISignalTransport
{
    /// <summary>The version of a topic that was never raised.</summary>
    const string NeverRaised = "0";

    /// <summary>Stores the topic's new version first, then marks that something changed.</summary>
    Task PublishAsync(SignalKey key, string version, CancellationToken ct);

    /// <summary>A value that differs after every <see cref="PublishAsync"/>; null when nothing was ever published.</summary>
    Task<string?> ReadChangeMarkerAsync(CancellationToken ct);

    /// <summary>The current versions. A topic that was never raised has <see cref="NeverRaised"/>.</summary>
    Task<IReadOnlyDictionary<SignalKey, string>> ReadVersionsAsync(IReadOnlyCollection<SignalKey> keys, CancellationToken ct);
}
