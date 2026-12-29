using System.Text.Json;
using Xunit;

namespace PS.AppPlatform.Tests;

public class SampleSettingsTests
{
    /// <summary>The sample opens no function to anonymous callers, so every call needs a token.</summary>
    [Fact]
    public void MultiTenantSample_opens_no_function_to_anonymous_callers()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, "AppPlatform.slnx")))
            folder = folder.Parent;
        Assert.NotNull(folder);
        using var json = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(folder!.FullName, "samples", "MultiTenantSample", "appsettings.json")));

        var authentication = json.RootElement.GetProperty("authentication");

        if (authentication.TryGetProperty("anonymousFunctions", out var anonymous))
        {
            Assert.Equal(JsonValueKind.Array, anonymous.ValueKind);
            Assert.Empty(anonymous.EnumerateArray());
        }
    }
}
