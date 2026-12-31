namespace PS.AppPlatform.Tenancy;

public interface ITenantContext
{
    bool IsResolved { get; }
    Guid? UserId { get; }
    Guid? TenantId { get; }

    /// <summary>The teams of the current tenant. Access checks use <see cref="TeamIds"/>; these are for display.</summary>
    IReadOnlyList<Guid> TeamIds { get; }
    IReadOnlySet<string> Roles { get; }

    /// <summary>
    /// The teams of <see cref="TeamIds"/> with their names, for display. Empty when the directory
    /// gives no names (an older management app, or a directory without team names).
    /// </summary>
    IReadOnlyList<TeamInfo> Teams => [];
}

/// <summary>Scoped. Written once per invocation by the middleware or the task runner.</summary>
public sealed class TenantContext : ITenantContext
{
    private bool _isResolved;
    private Guid? _userId;
    private Guid? _tenantId;
    private IReadOnlyList<Guid> _teamIds = [];
    private IReadOnlySet<string> _roles = new HashSet<string>();
    private IReadOnlyList<TeamInfo> _teams = [];

    public bool IsResolved => _isResolved;
    public Guid? UserId => _userId;
    public Guid? TenantId => _tenantId;
    public IReadOnlyList<Guid> TeamIds => _teamIds;
    public IReadOnlySet<string> Roles => _roles;
    public IReadOnlyList<TeamInfo> Teams => _teams;

    public void Set(
        Guid userId,
        Guid tenantId,
        IReadOnlyList<Guid> teamIds,
        IEnumerable<string> roles,
        IReadOnlyList<TeamInfo>? teams = null)
    {
        if (_isResolved)
        {
            throw new InvalidOperationException("TenantContext.Set() called more than once per request scope");
        }

        _isResolved = true;
        _userId = userId;
        _tenantId = tenantId;
        _teamIds = teamIds;
        _roles = new HashSet<string>(roles, StringComparer.OrdinalIgnoreCase);
        _teams = teams ?? [];
    }

    /// <summary>A registered user with no tenant selected, for [TenantOptional] endpoints.</summary>
    public void SetUser(Guid userId)
    {
        if (_isResolved)
        {
            throw new InvalidOperationException("TenantContext.SetUser() called more than once per request scope");
        }

        _isResolved = true;
        _userId = userId;
        _tenantId = null;
        _teamIds = [];
        _roles = new HashSet<string>();
        _teams = [];
    }

    public void SetSystem(Guid tenantId)
    {
        if (_isResolved)
        {
            throw new InvalidOperationException("TenantContext.SetSystem() called more than once per request scope");
        }

        _isResolved = true;
        _userId = null;
        _tenantId = tenantId;
        _teamIds = [];
        _roles = new HashSet<string>();
        _teams = [];
    }
}
