using System;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;


namespace Mississippi.Reservoir.Client;

/// <summary>
///     Provides JavaScript interop for Redux DevTools communication.
/// </summary>
internal sealed class ReservoirDevToolsInterop : IAsyncDisposable
{
    private IJSObjectReference? module;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ReservoirDevToolsInterop" /> class.
    /// </summary>
    /// <param name="jsRuntime">The JavaScript runtime.</param>
    /// <param name="logger">The logger for browser disconnections.</param>
    public ReservoirDevToolsInterop(
        IJSRuntime jsRuntime,
        ILogger<ReservoirDevToolsInterop> logger
    )
    {
        ArgumentNullException.ThrowIfNull(jsRuntime);
        ArgumentNullException.ThrowIfNull(logger);
        JsRuntime = jsRuntime;
        Logger = logger;
    }

    private IJSRuntime JsRuntime { get; }

    private ILogger<ReservoirDevToolsInterop> Logger { get; }

    /// <summary>
    ///     Connects to the Redux DevTools extension.
    /// </summary>
    /// <param name="options">The DevTools options payload.</param>
    /// <param name="dotNetRef">The .NET object reference for callbacks.</param>
    /// <returns>True if connection succeeded.</returns>
    public async ValueTask<bool> ConnectAsync(
        object options,
        DotNetObjectReference<ReduxDevToolsService> dotNetRef
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(dotNetRef);
        try
        {
            if (module is null)
            {
                string assemblyName = typeof(ReservoirDevToolsInterop).Assembly.GetName().Name ?? "Reservoir.Client";
                string modulePath = $"./_content/{assemblyName}/mississippi.reservoir.devtools.js";
                module = await JsRuntime.InvokeAsync<IJSObjectReference>("import", modulePath);
            }

            return await module.InvokeAsync<bool>("connect", options, dotNetRef);
        }
        catch (JSDisconnectedException ex)
        {
            Logger.DevToolsDisconnected(ex, module is null ? "import" : "connect");
            return false;
        }
    }

    /// <summary>
    ///     Disconnects from the Redux DevTools extension.
    /// </summary>
    /// <returns>True if the module received the call.</returns>
    public ValueTask<bool> DisconnectAsync() => InvokeModuleAsync("disconnect");

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (module is not null)
        {
            await module.DisposeAsync();
            module = null;
        }
    }

    /// <summary>
    ///     Initializes the DevTools state.
    /// </summary>
    /// <param name="state">The initial state.</param>
    /// <returns>True if the module received the call.</returns>
    public ValueTask<bool> InitAsync(
        object state
    ) =>
        InvokeModuleAsync("init", state);

    /// <summary>
    ///     Sends an action and state update to DevTools.
    /// </summary>
    /// <param name="action">The action payload.</param>
    /// <param name="state">The updated state.</param>
    /// <returns>True if the module received the call.</returns>
    public ValueTask<bool> SendAsync(
        object action,
        object state
    ) =>
        InvokeModuleAsync("send", action, state);

    private async ValueTask<bool> InvokeModuleAsync(
        string identifier,
        params object[] arguments
    )
    {
        if (module is null)
        {
            return false;
        }

        try
        {
            await module.InvokeVoidAsync(identifier, arguments);
            return true;
        }
        catch (JSDisconnectedException ex)
        {
            Logger.DevToolsDisconnected(ex, identifier);
            return false;
        }
    }
}