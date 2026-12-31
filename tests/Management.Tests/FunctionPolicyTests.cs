using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Azure.Functions.Worker;
using PS.AppPlatform.Auth;
using Xunit;

namespace PS.Management.Tests;

/// <summary>
/// Everything needs the admin role (authentication:requiredRole) unless a function opts out. These lists
/// are the opt-outs. A new entry is a security decision, not a test fix.
/// </summary>
public class FunctionPolicyTests
{
    private static readonly List<(string Name, string? Route, MethodInfo Method)> Functions =
        typeof(Program).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            .Select(m => (Attribute: m.GetCustomAttribute<FunctionAttribute>(), Method: m))
            .Where(x => x.Attribute != null)
            .Select(x => (x.Attribute!.Name, Route(x.Method), x.Method))
            .ToList();

    private static string? Route(MethodInfo method) =>
        method.GetParameters()
            .Select(p => p.GetCustomAttribute<HttpTriggerAttribute>()?.Route)
            .FirstOrDefault(r => r != null);

    private static IEnumerable<T> On<T>(MethodInfo method) where T : Attribute =>
        method.GetCustomAttributes<T>().Concat(method.DeclaringType!.GetCustomAttributes<T>());

    [Fact]
    public void AnyAuthenticatedUser_MayCallOnlyThese() =>
        Assert.Equal(
            ["AcceptInvitation", "GetMyTenants", "GetUserMemberships", "PreviewInvitation", "RegisterApplication"],
            Functions
                .Where(f => On<AuthorizeAttribute>(f.Method).Any(a => a.Policy == PlatformPolicies.AuthenticatedOnly))
                .Select(f => f.Name).Order(StringComparer.Ordinal));

    [Fact]
    public void AnonymousCallers_MayCallOnlyThese() =>
        Assert.Equal(
            ["GetAnonymousSignals", "GetHealth", "GetWebAppConfiguration", "StaticContent"],
            Functions
                .Where(f => On<AllowAnonymousAttribute>(f.Method).Any())
                .Select(f => f.Name).Order(StringComparer.Ordinal));

    [Fact]
    public void EveryAdminFunction_KeepsTheAdminRequirement()
    {
        var admin = Functions.Where(f => f.Route?.StartsWith("api/admin/", StringComparison.Ordinal) == true).ToList();

        Assert.Equal(23, admin.Count);
        Assert.All(admin, f =>
        {
            Assert.Empty(On<AllowAnonymousAttribute>(f.Method));
            Assert.DoesNotContain(On<AuthorizeAttribute>(f.Method), a => a.Policy != null);
        });
    }
}
