using System;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.JSInterop;


namespace Mississippi.Reservoir.Client.L0Tests;

/// <summary>Records the calls to the DevTools module without running a browser.</summary>
internal sealed class DevToolsJsRuntime : IJSRuntime
{
    /// <summary>Gets or sets the number of connection attempts.</summary>
    internal int ConnectCount { get; set; }

    /// <summary>Gets or sets a value indicating whether the extension accepts a connection.</summary>
    internal bool ConnectResult { get; set; } = true;

    /// <summary>Gets or sets the operation interrupted by a simulated disconnection.</summary>
    internal string? DisconnectOn { get; set; }

    /// <summary>Gets the number of module imports.</summary>
    internal int ImportCount { get; private set; }

    /// <summary>Gets or sets the number of initial state updates.</summary>
    internal int InitCount { get; set; }

    /// <summary>Gets or sets the callback that controls when initialization finishes.</summary>
    internal Func<Task> OnInitAsync { get; set; } = () => Task.CompletedTask;

    /// <summary>Gets or sets the callback for action and state payloads.</summary>
    internal Action<object?[]>? OnSend { get; set; }

    /// <summary>Gets or sets the number of attempted sends.</summary>
    internal int SendCount { get; set; }

    /// <inheritdoc />
    public ValueTask<TValue> InvokeAsync<TValue>(
        string identifier,
        object?[]? args
    )
    {
        if (identifier != "import")
        {
            throw new ArgumentOutOfRangeException(nameof(identifier), identifier, "Expected a module import.");
        }

        ImportCount++;
        if (identifier == DisconnectOn)
        {
            throw new JSDisconnectedException("Browser disconnected.");
        }

        return new((TValue)(object)new DevToolsJsModule(this));
    }

    /// <inheritdoc />
    public ValueTask<TValue> InvokeAsync<TValue>(
        string identifier,
        CancellationToken cancellationToken,
        object?[]? args
    ) =>
        throw new NotSupportedException("DevTools uses the overload without a cancellation token.");
}