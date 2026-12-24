using PS.AppPlatform.Data;
using Xunit;

namespace PS.AppPlatform.Tests;

public class ConnectionProbeTests
{
    [Theory]
    [InlineData(40613)]
    [InlineData(40197)]
    [InlineData(40501)]
    [InlineData(49918)]
    [InlineData(49919)]
    [InlineData(49920)]
    [InlineData(-2)]
    public void Classify_TransientNumbers_ReturnsTransient(int errorNumber)
    {
        var result = ConnectionProbeClassifier.Classify(new[] { errorNumber }, "test message");
        Assert.True(result.Transient);
        Assert.False(result.Available);
    }

    [Theory]
    [InlineData(18456)]
    [InlineData(40615)]
    [InlineData(4060)]
    [InlineData(0)]
    public void Classify_NonTransientNumbers_ReturnsNotTransient(int errorNumber)
    {
        var result = ConnectionProbeClassifier.Classify(new[] { errorNumber }, "test message");
        Assert.False(result.Transient);
        Assert.False(result.Available);
    }

    [Fact]
    public void Classify_MixedErrorNumbers_IsTransientIfAnyTransient()
    {
        var result = ConnectionProbeClassifier.Classify(new[] { 18456, 40613 }, "test message");
        Assert.True(result.Transient);
        Assert.False(result.Available);
    }

    [Fact]
    public void Classify_TimeoutException_ReturnsTransient()
    {
        var ex = new TimeoutException("timeout occurred");
        var result = ConnectionProbeClassifier.Classify(ex);
        Assert.True(result.Transient);
        Assert.False(result.Available);
        Assert.Equal("timeout occurred", result.Reason);
    }

    [Fact]
    public void Classify_InvalidOperationException_ReturnsNotTransient()
    {
        var ex = new InvalidOperationException("invalid operation");
        var result = ConnectionProbeClassifier.Classify(ex);
        Assert.False(result.Transient);
        Assert.False(result.Available);
        Assert.Equal("invalid operation", result.Reason);
    }

    [Fact]
    public void Classify_ExceptionWithTimeoutInner_ReturnsTransient()
    {
        var inner = new TimeoutException("inner timeout");
        var ex = new InvalidOperationException("outer", inner);
        var result = ConnectionProbeClassifier.Classify(ex);
        Assert.True(result.Transient);
        Assert.False(result.Available);
    }
}
