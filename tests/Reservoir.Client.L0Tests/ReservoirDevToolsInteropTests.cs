using System;

using Microsoft.Extensions.Logging.Abstractions;


namespace Mississippi.Reservoir.Client.L0Tests;

/// <summary>
///     Tests for ReservoirDevToolsInterop.
/// </summary>
public sealed class ReservoirDevToolsInteropTests
{
    /// <summary>
    ///     Constructor should throw when jsRuntime is null.
    /// </summary>
    [Fact]
    public void ConstructorThrowsWhenJsRuntimeIsNull()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new ReservoirDevToolsInterop(
            null!,
            NullLogger<ReservoirDevToolsInterop>.Instance));
    }

    /// <summary>
    ///     Reject a missing logger before the first browser call.
    /// </summary>
    [Fact]
    public void ConstructorThrowsWhenLoggerIsNull()
    {
        Assert.Throws<ArgumentNullException>(() => new ReservoirDevToolsInterop(new DevToolsJsRuntime(), null!));
    }
}