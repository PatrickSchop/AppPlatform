namespace PS.AppPlatform.Signals;

/// <summary>
/// Tells waiting front-ends that a topic changed. Call it after the database commit. A signal carries
/// no data: the client reads the change through the normal, authorized endpoint. Neither method throws;
/// a failure is logged, and clients then see the change at their next slow refresh. When signals are off
/// (signals:enabled) they do nothing. Cancelling the token does not stop the write: the change is already saved.
/// </summary>
public interface ISignalPublisher
{
    /// <summary>Raises the topic for the current request's tenant or user.</summary>
    Task RaiseAsync(SignalTopic topic, CancellationToken ct = default);

    /// <summary>
    /// Raises the topic for a named tenant, user or resource. A topic with the scope Resource always
    /// needs a target: without one nothing is raised.
    /// </summary>
    Task RaiseAsync(SignalTopic topic, SignalTarget target, CancellationToken ct = default);
}
