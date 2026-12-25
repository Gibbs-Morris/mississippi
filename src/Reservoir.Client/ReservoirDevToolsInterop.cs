using System;
using System.Threading.Tasks;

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
    public ReservoirDevToolsInterop(
        IJSRuntime jsRuntime
    )
    {
        ArgumentNullException.ThrowIfNull(jsRuntime);
        JsRuntime = jsRuntime;
    }

    private IJSRuntime JsRuntime { get; }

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
        catch (JSDisconnectedException)
        {
            return false;
        }
    }

    /// <summary>
    ///     Disconnects from the Redux DevTools extension.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    public ValueTask DisconnectAsync() => InvokeModuleAsync("disconnect");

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
    /// <returns>A task representing the asynchronous operation.</returns>
    public ValueTask InitAsync(
        object state
    ) =>
        InvokeModuleAsync("init", state);

    /// <summary>
    ///     Sends an action and state update to DevTools.
    /// </summary>
    /// <param name="action">The action payload.</param>
    /// <param name="state">The updated state.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public ValueTask SendAsync(
        object action,
        object state
    ) =>
        InvokeModuleAsync("send", action, state);

    private async ValueTask InvokeModuleAsync(
        string identifier,
        params object[] arguments
    )
    {
        if (module is null)
        {
            return;
        }

        try
        {
            await module.InvokeVoidAsync(identifier, arguments);
        }
        catch (JSDisconnectedException)
        {
            // Drop this update but keep the module for a temporary circuit reconnect.
        }
    }
}
