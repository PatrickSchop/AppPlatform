using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace PS.AppPlatform.Signals;

/// <summary>The store of the signals cannot be reached, so a wait would miss changes.</summary>
public sealed class SignalsUnavailableException(Exception inner)
    : Exception("The signal store cannot be reached.", inner);

/// <summary>
/// Singleton that holds the waiting clients of this instance. While at least one client waits, one loop
/// polls the transport for all of them; it stops with the last one, so an unused app does nothing.
/// </summary>
public sealed class SignalHub(ISignalTransport transport, IOptions<SignalOptions> options, ILogger<SignalHub> logger)
{
    /// <summary>The version of a topic that was never raised.</summary>
    public const string NeverRaised = "0";

    private static readonly IReadOnlyDictionary<SignalKey, string> Nothing = new Dictionary<SignalKey, string>();

    private readonly Lock _lock = new();
    private readonly HashSet<Waiter> _waiters = [];
    private bool _polling;

    internal bool IsPolling { get { lock (_lock) return _polling; } }
    internal int WaiterCount { get { lock (_lock) return _waiters.Count; } }

    /// <summary>
    /// Waits until one of the topics has another version than the client last saw. Returns the changed
    /// topics with their versions, or an empty result after <paramref name="timeout"/>.
    /// </summary>
    /// <exception cref="SignalsUnavailableException">The transport failed, now or during the wait.</exception>
    public async Task<IReadOnlyDictionary<SignalKey, string>> WaitAsync(
        IReadOnlyDictionary<SignalKey, string> known, TimeSpan timeout, CancellationToken ct)
    {
        var waiter = new Waiter(known);

        // Register first, compare second: a signal raised in between is then seen by one of the two.
        Add(waiter);
        try
        {
            try
            {
                waiter.Offer(await transport.ReadVersionsAsync(known.Keys.ToList(), ct));
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogError(ex, "Could not read signal versions");
                throw new SignalsUnavailableException(ex);
            }

            return await waiter.Changed.WaitAsync(timeout, ct);
        }
        catch (TimeoutException)
        {
            return Nothing;
        }
        finally
        {
            Remove(waiter);
        }
    }

    /// <summary>Wakes the clients waiting on this instance at once, without the next poll.</summary>
    internal void NotifyLocal(SignalKey key, string version) =>
        Offer(new Dictionary<SignalKey, string> { [key] = version });

    private void Offer(IReadOnlyDictionary<SignalKey, string> versions)
    {
        foreach (var waiter in Snapshot())
        {
            waiter.Offer(versions);
        }
    }

    private Waiter[] Snapshot()
    {
        lock (_lock) return [.. _waiters];
    }

    private void Remove(Waiter waiter)
    {
        lock (_lock) _waiters.Remove(waiter);
    }

    private void Add(Waiter waiter)
    {
        lock (_lock)
        {
            _waiters.Add(waiter);
            if (_polling)
            {
                return;
            }
            _polling = true;
        }

        // The loop outlives the request that starts it. Suppressing the flow keeps that request's
        // context (Functions invocation, logging scope, tracing) out of the loop; a detached task that
        // carried it once stalled when the request ended.
        using (ExecutionContext.SuppressFlow())
        {
            _ = Task.Run(PollAsync);
        }
    }

    private async Task PollAsync()
    {
        var interval = TimeSpan.FromMilliseconds(options.Value.PollIntervalMs);
        string? lastMarker = null;
        var first = true;

        while (true)
        {
            Waiter[] present;
            lock (_lock)
            {
                if (_waiters.Count == 0)
                {
                    _polling = false;
                    return;
                }
                present = [.. _waiters];
            }

            try
            {
                var marker = await transport.ReadChangeMarkerAsync(CancellationToken.None);
                if (first || marker != lastMarker)
                {
                    // Taken after the marker was read. A client that registers later reads its own versions.
                    var keys = Snapshot().SelectMany(w => w.Keys).Distinct().ToList();
                    Offer(await transport.ReadVersionsAsync(keys, CancellationToken.None));
                    lastMarker = marker;
                    first = false;
                }
            }
            catch (Exception ex)
            {
                // Never let clients wait for signals that cannot arrive. They back off and ask again.
                // Only those present when this poll began: a client that came later has read the store
                // itself, and the next poll serves it or ends its wait.
                logger.LogError(ex, "Could not poll for signals; ending the waits on this instance");
                foreach (var waiter in present)
                {
                    waiter.Fail(new SignalsUnavailableException(ex));
                }
            }

            await Task.Delay(interval);
        }
    }

    private sealed class Waiter(IReadOnlyDictionary<SignalKey, string> known)
    {
        private readonly TaskCompletionSource<IReadOnlyDictionary<SignalKey, string>> _changed =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<IReadOnlyDictionary<SignalKey, string>> Changed => _changed.Task;
        public IEnumerable<SignalKey> Keys => known.Keys;

        public void Fail(Exception error) => _changed.TrySetException(error);

        public void Offer(IReadOnlyDictionary<SignalKey, string> versions)
        {
            var changed = versions
                .Where(v => known.TryGetValue(v.Key, out var seen) && seen != v.Value)
                .ToDictionary(v => v.Key, v => v.Value);
            if (changed.Count > 0)
            {
                _changed.TrySetResult(changed);
            }
        }
    }
}
