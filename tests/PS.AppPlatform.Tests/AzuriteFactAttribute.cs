using System.Net.Sockets;
using Xunit;

namespace PS.AppPlatform.Tests;

/// <summary>
/// A test that needs Azurite's table service on 127.0.0.1:10002. Skipped when it does not run locally;
/// never skipped in CI, so a missing Azurite fails the build instead of hiding the test.
/// </summary>
public sealed class AzuriteFactAttribute : FactAttribute
{
    private static readonly bool Available = Probe();

    public AzuriteFactAttribute()
    {
        if (!Available && Environment.GetEnvironmentVariable("CI") is null or "")
        {
            Skip = "Azurite is not running: azurite-table --location <folder> --skipApiVersionCheck";
        }
    }

    private static bool Probe()
    {
        try
        {
            using var client = new TcpClient();
            return client.ConnectAsync("127.0.0.1", 10002).Wait(TimeSpan.FromSeconds(1));
        }
        catch (AggregateException)
        {
            return false;
        }
    }
}
