using Microsoft.AspNetCore.Http;

namespace PS.AppPlatform.Signals;

/// <summary>
/// Says which resource a request may wait for on a topic with the scope <see cref="SignalScope.Resource"/>.
/// The app registers one resolver with <c>services.AddSignalResourceResolver&lt;T&gt;()</c>; a topic with
/// that scope without a resolver stops the host.
/// </summary>
/// <remarks>
/// <para>
/// The platform calls the resolver on every wait, for every resource topic, so cache the answer, also
/// a refusal.
/// </para>
/// <para>
/// The platform does not check that the resource belongs to the caller's tenant: the resolver must do
/// that, and refuse a resource of another tenant.
/// </para>
/// <para>
/// On the signed-in endpoint <see cref="PS.AppPlatform.Tenancy.ITenantContext"/> is filled; on the
/// anonymous endpoint nobody is signed in, and it is not.
/// </para>
/// <para>
/// The resolver reads what it needs, such as a token header, from the request. It must not log that value.
/// </para>
/// </remarks>
public interface ISignalResourceResolver
{
    /// <summary>The resource this request may wait for on this topic, or null to refuse.</summary>
    Task<Guid?> ResolveAsync(HttpRequest request, SignalTopic topic, CancellationToken ct);
}
