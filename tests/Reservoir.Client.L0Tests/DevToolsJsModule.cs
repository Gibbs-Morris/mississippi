using System;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.JSInterop;


namespace Mississippi.Reservoir.Client.L0Tests;

/// <summary>Records calls made on the imported DevTools module.</summary>
internal readonly record struct DevToolsJsModule : IJSObjectReference
{
    /// <summary>Initializes a new instance of the <see cref="DevToolsJsModule" /> struct.</summary>
    /// <param name="runtime">The runtime that owns the recorded calls.</param>
    internal DevToolsJsModule(
        DevToolsJsRuntime runtime
    ) =>
        Runtime = runtime;

    private DevToolsJsRuntime Runtime { get; }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    /// <inheritdoc />
    public async ValueTask<TValue> InvokeAsync<TValue>(
        string identifier,
        object?[]? args
    )
    {
        if (identifier == Runtime.DisconnectOn)
        {
            throw new JSDisconnectedException("Browser disconnected.");
        }

        switch (identifier)
        {
            case "connect":
                Runtime.ConnectCount++;
                return (TValue)(object)Runtime.ConnectResult;
            case "init":
                Runtime.InitCount++;
                await Runtime.OnInitAsync();
                break;
            case "send":
                Runtime.SendCount++;
                Runtime.OnSend?.Invoke(args ?? []);
                break;
            case "disconnect":
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(identifier), identifier, "Unexpected DevTools call.");
        }

        return default!;
    }

    /// <inheritdoc />
    public ValueTask<TValue> InvokeAsync<TValue>(
        string identifier,
        CancellationToken cancellationToken,
        object?[]? args
    ) =>
        throw new NotSupportedException("DevTools uses the overload without a cancellation token.");
}