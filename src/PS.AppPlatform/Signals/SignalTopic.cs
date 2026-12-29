namespace PS.AppPlatform.Signals;

/// <summary>Who shares one version of a topic, and so who is told when it changes.</summary>
public enum SignalScope
{
    /// <summary>Everyone who uses the app.</summary>
    App,
    /// <summary>The members of one tenant. In TenancyMode.None there are no tenants: the same as App.</summary>
    Tenant,
    /// <summary>One registered user. Needs TenancyMode.Single or Multi.</summary>
    User
}

/// <summary>
/// Something a front-end can wait for. The name is what the client sends; the scope decides, on the
/// server, whose changes it hears about.
/// </summary>
public sealed record SignalTopic
{
    public SignalTopic(string name, SignalScope scope)
    {
        if (!IsValidName(name))
        {
            throw new ArgumentException(
                $"'{name}' is not a valid topic name: use 1 to 50 lowercase letters, digits and dashes, starting with a letter.",
                nameof(name));
        }

        Name = name;
        Scope = scope;
    }

    public string Name { get; }
    public SignalScope Scope { get; }

    internal static bool IsValidName(string? name) =>
        name is { Length: > 0 and <= 50 }
        && name[0] is >= 'a' and <= 'z'
        && name.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');
}

/// <summary>Names the tenant or user of a signal, for code that runs without a request (background work).</summary>
public sealed record SignalTarget
{
    private SignalTarget(SignalScope scope, Guid id) => (Scope, Id) = (scope, id);

    internal SignalScope Scope { get; }
    internal Guid Id { get; }

    public static SignalTarget Tenant(Guid tenantId) => new(SignalScope.Tenant, tenantId);
    public static SignalTarget User(Guid userId) => new(SignalScope.User, userId);
}
