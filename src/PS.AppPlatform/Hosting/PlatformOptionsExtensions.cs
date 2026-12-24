using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace PS.AppPlatform.Hosting;

public static class PlatformEnvironment
{
    /// <summary>Same rule as <see cref="HostingEnvironment"/>: DEV_ENVIRONMENT=development.</summary>
    public static bool IsDevelopment(IConfiguration configuration) =>
        string.Equals(configuration["DEV_ENVIRONMENT"], "development", StringComparison.OrdinalIgnoreCase);
}

public static class PlatformOptionsExtensions
{
    /// <summary>
    /// Binds <typeparamref name="T"/> to <paramref name="sectionName"/> and validates it when the host
    /// starts (and on first use outside a host). <paramref name="validate"/> returns every problem;
    /// an empty result means valid. The second argument says whether the app runs in Development.
    /// </summary>
    public static OptionsBuilder<T> AddValidatedOptions<T>(
        this IServiceCollection services,
        IConfiguration configuration,
        string sectionName,
        Func<T, bool, IEnumerable<string>> validate)
        where T : class
    {
        var isDevelopment = PlatformEnvironment.IsDevelopment(configuration);
        services.AddSingleton<IValidateOptions<T>>(
            new DelegateOptionsValidator<T>(options => validate(options, isDevelopment).ToList(), sectionName));
        return services.AddOptions<T>()
            .Bind(configuration.GetSection(sectionName))
            .ValidateOnStart();
    }

    /// <summary>Reads (and so validates) <typeparamref name="T"/> now; throws OptionsValidationException when invalid.</summary>
    public static T ValidateNow<T>(this IServiceProvider services) where T : class =>
        services.GetRequiredService<IOptions<T>>().Value;
}

internal sealed class DelegateOptionsValidator<T>(Func<T, IReadOnlyList<string>> validate, string sectionName)
    : IValidateOptions<T> where T : class
{
    public ValidateOptionsResult Validate(string? name, T options)
    {
        var failures = validate(options);
        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures.Select(f => $"{sectionName}: {f}"));
    }
}
