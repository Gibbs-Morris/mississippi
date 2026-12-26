using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;

using Mississippi.Reservoir.Abstractions;
using Mississippi.Reservoir.Abstractions.Actions;
using Mississippi.Reservoir.Abstractions.Events;
using Mississippi.Reservoir.Client.Components.Organisms.ReservoirDevToolsInitializer;


namespace Mississippi.Reservoir.Client;

/// <summary>
///     Scoped service that integrates the Reservoir store with Redux DevTools.
/// </summary>
/// <remarks>
///     <para>
///         This service subscribes to <see cref="IStore.StoreEvents" /> to observe store activity
///         and reports actions and state to the Redux DevTools browser extension via JavaScript interop.
///     </para>
///     <para>
///         Time-travel commands from DevTools (jump-to-state, reset, rollback, etc.) are translated
///         into system actions dispatched to the store, maintaining unidirectional data flow.
///     </para>
///     <para>
///         This service must be registered as scoped to match the lifetime of <see cref="IStore" />.
///         Initialize it via <see cref="ReservoirDevToolsInitializerComponent" /> or by calling
///         <see cref="Initialize" /> after the Blazor rendering context is available.
///     </para>
/// </remarks>
internal sealed class ReduxDevToolsService : IAsyncDisposable
{
    private readonly SemaphoreSlim devToolsLock = new(1, 1);

    private IReadOnlyDictionary<string, object> committedSnapshot;

    private bool devToolsConnected;

    private DotNetObjectReference<ReduxDevToolsService>? dotNetRef;

    private bool isDisposed;

    private bool isInitialized;

    private IDisposable? storeEventsSubscription;

    private bool suppressDevToolsUpdates;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ReduxDevToolsService" /> class.
    /// </summary>
    /// <param name="store">The store to observe. Must be scoped to match this service's lifetime.</param>
    /// <param name="interop">The DevTools JavaScript interop.</param>
    /// <param name="options">The DevTools options.</param>
    /// <param name="initializationTracker">The initialization tracker for missing component detection.</param>
    /// <param name="logger">The logger for DevTools connection status.</param>
    /// <param name="hostEnvironment">The optional host environment for environment checks.</param>
    public ReduxDevToolsService(
        IStore store,
        ReservoirDevToolsInterop interop,
        IOptions<ReservoirDevToolsOptions> options,
        DevToolsInitializationTracker initializationTracker,
        ILogger<ReduxDevToolsService> logger,
        IHostEnvironment? hostEnvironment = null
    )
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(interop);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(initializationTracker);
        ArgumentNullException.ThrowIfNull(logger);
        Store = store;
        Interop = interop;
        Options = options.Value;
        InitializationTracker = initializationTracker;
        Logger = logger;
        HostEnvironment = hostEnvironment;
        committedSnapshot = new Dictionary<string, object>(StringComparer.Ordinal);
    }

    private IHostEnvironment? HostEnvironment { get; }

    private DevToolsInitializationTracker InitializationTracker { get; }

    private ReservoirDevToolsInterop Interop { get; }

    private ILogger<ReduxDevToolsService> Logger { get; }

    private ReservoirDevToolsOptions Options { get; }

    private IStore Store { get; }

    private static string? TryExtractImportedStateJson(
        JsonElement payload
    )
    {
        if (!payload.TryGetProperty("nextLiftedState", out JsonElement nextLiftedState))
        {
            return null;
        }

        if (!nextLiftedState.TryGetProperty("computedStates", out JsonElement computedStates))
        {
            return null;
        }

        if (computedStates.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        using JsonElement.ArrayEnumerator enumerator = computedStates.EnumerateArray();
        JsonElement lastState = default;
        foreach (JsonElement element in enumerator)
        {
            lastState = element;
        }

        if (lastState.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!lastState.TryGetProperty("state", out JsonElement stateElement))
        {
            return null;
        }

        return stateElement.GetRawText();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (isDisposed)
        {
            return;
        }

        isDisposed = true;
        storeEventsSubscription?.Dispose();
        storeEventsSubscription = null;
        dotNetRef?.Dispose();
        dotNetRef = null;
        devToolsLock.Dispose();
        await Task.CompletedTask;
    }

    /// <summary>
    ///     Initializes the DevTools service and begins observing store events.
    /// </summary>
    /// <remarks>
    ///     Call this method after the Blazor rendering context is available,
    ///     typically in <c>OnAfterRenderAsync</c> with <c>firstRender = true</c>.
    ///     Safe to call multiple times; only the first call has effect.
    /// </remarks>
    public void Initialize()
    {
        if (isInitialized)
        {
            return;
        }

        isInitialized = true;
        if (!IsEnabled())
        {
            return;
        }

        // Signal that initialization was called (for missing component detection)
        InitializationTracker.WasInitialized = true;

        // Dispose any previous subscription before creating a new one
        storeEventsSubscription?.Dispose();

        // Initialize committed snapshot
        committedSnapshot = Store.GetStateSnapshot();

        // Subscribe to store events
        storeEventsSubscription = Store.StoreEvents.Subscribe(new StoreEventObserver(this));
    }

    /// <summary>
    ///     Handles messages from the Redux DevTools extension.
    /// </summary>
    /// <param name="messageJson">The JSON message from DevTools.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [JSInvokable]
    public async Task OnDevToolsMessageAsync(
        string messageJson
    )
    {
        if (!isInitialized)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(messageJson))
        {
            return;
        }

        ReservoirDevToolsMessage? message = DeserializeMessage(messageJson);
        if (message is null)
        {
            return;
        }

        await HandleDevToolsMessageAsync(message);
    }

    /// <summary>
    ///     Stops observing store events.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         This method unsubscribes from store events so new actions are no longer sent to DevTools,
    ///         clears the connection state, and disconnects from the DevTools extension.
    ///     </para>
    ///     <para>
    ///         For full cleanup including releasing JS module references, use <see cref="DisposeAsync" />.
    ///     </para>
    /// </remarks>
    public void Stop()
    {
        storeEventsSubscription?.Dispose();
        storeEventsSubscription = null;
        isInitialized = false;
        devToolsConnected = false;
        dotNetRef?.Dispose();
        dotNetRef = null;
        _ = Interop.DisconnectAsync().AsTask();
    }

    private Dictionary<string, object?> BuildOptionsPayload()
    {
        Dictionary<string, object?> payload = new(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(Options.Name))
        {
            payload["name"] = Options.Name;
        }

        if (Options.MaxAge.HasValue)
        {
            payload["maxAge"] = Options.MaxAge.Value;
        }

        if (Options.Latency.HasValue)
        {
            payload["latency"] = Options.Latency.Value;
        }

        if (Options.AutoPause.HasValue)
        {
            payload["autoPause"] = Options.AutoPause.Value;
        }

        foreach (KeyValuePair<string, object?> option in Options.AdditionalOptions)
        {
            payload[option.Key] = option.Value;
        }

        return payload;
    }

    private object CreateActionPayload(
        IAction action
    )
    {
        object? sanitized = Options.ActionSanitizer?.Invoke(action);
        if (sanitized is not null)
        {
            return sanitized;
        }

        // Serialize action using its runtime type to capture all properties.
        // IAction is a marker interface with no properties, so we must use
        // the concrete type for proper serialization to DevTools.
        string actionJson = JsonSerializer.Serialize(action, action.GetType(), Options.SerializerOptions);
        JsonElement actionElement = JsonSerializer.Deserialize<JsonElement>(actionJson, Options.SerializerOptions);
        return new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["type"] = action.GetType().Name,
            ["payload"] = actionElement,
        };
    }

    private object CreateStatePayload(
        IReadOnlyDictionary<string, object> snapshot
    )
    {
        object? sanitized = Options.StateSanitizer?.Invoke(snapshot);
        if (sanitized is not null)
        {
            return sanitized;
        }

        // Serialize each feature state using its runtime type to capture all properties.
        // Feature states implement IFeatureState (marker interface), so we must use
        // concrete types for proper serialization to DevTools.
        Dictionary<string, JsonElement> serializedSnapshot = new(StringComparer.Ordinal);
        foreach (KeyValuePair<string, object> kvp in snapshot)
        {
            string stateJson = JsonSerializer.Serialize(kvp.Value, kvp.Value.GetType(), Options.SerializerOptions);
            JsonElement stateElement = JsonSerializer.Deserialize<JsonElement>(stateJson, Options.SerializerOptions);
            serializedSnapshot[kvp.Key] = stateElement;
        }

        return serializedSnapshot;
    }

    private ReservoirDevToolsMessage? DeserializeMessage(
        string messageJson
    )
    {
        try
        {
            return JsonSerializer.Deserialize<ReservoirDevToolsMessage>(messageJson, Options.SerializerOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<bool> EnsureConnectedAsync()
    {
        if (!IsEnabled() || storeEventsSubscription is not { } subscription)
        {
            return false;
        }

        if (devToolsConnected)
        {
            return true;
        }

        await devToolsLock.WaitAsync();
        try
        {
            if (!ReferenceEquals(subscription, storeEventsSubscription))
            {
                return false;
            }

            if (devToolsConnected)
            {
                return true;
            }

            dotNetRef ??= DotNetObjectReference.Create(this);
            bool connected = await Interop.ConnectAsync(BuildOptionsPayload(), dotNetRef);
            if (!connected || !await InitializeStateAsync(subscription))
            {
                Logger.DevToolsConnectionFailed();
                return false;
            }

            Logger.DevToolsConnected();

            // Note: committedSnapshot is NOT updated here - it was set in constructor
            // and should only be updated via explicit COMMIT command
            return true;
        }
        catch (JSException)
        {
            Logger.DevToolsConnectionFailed();
            return false;
        }
        catch (InvalidOperationException)
        {
            Logger.DevToolsConnectionFailed();
            return false;
        }
        finally
        {
            devToolsLock.Release();
        }
    }

    /// <summary>
    ///     Executes an action while suppressing DevTools updates.
    /// </summary>
    /// <remarks>
    ///     Used when dispatching system actions that originate from DevTools itself
    ///     to prevent feedback loops.
    /// </remarks>
    private void ExecuteWithSuppression(
        Action action
    )
    {
        suppressDevToolsUpdates = true;
        try
        {
            action();
        }
        finally
        {
            suppressDevToolsUpdates = false;
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "JSON parsing failures should not crash the service")]
    private async Task HandleDevToolsMessageAsync(
        ReservoirDevToolsMessage message
    )
    {
        if (!string.Equals(message.Type, "DISPATCH", StringComparison.Ordinal))
        {
            return;
        }

        if (message.Payload is null)
        {
            return;
        }

        if (message.Payload.Value.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (!message.Payload.Value.TryGetProperty("type", out JsonElement payloadTypeElement))
        {
            return;
        }

        string? payloadType = payloadTypeElement.GetString();
        if (string.IsNullOrWhiteSpace(payloadType))
        {
            return;
        }

        switch (payloadType)
        {
            case "JUMP_TO_STATE":
            case "JUMP_TO_ACTION":
                if (!string.IsNullOrWhiteSpace(message.State))
                {
                    bool stateApplied = TryRestoreStateFromJson(message.State);
                    if (!stateApplied)
                    {
                        // Re-sync DevTools with current store state when strict mode rejects the jump
                        await InitDevToolsAsync();
                    }
                }

                break;
            case "RESET":
                ExecuteWithSuppression(() => Store.Dispatch(new ResetToInitialStateAction()));
                await InitDevToolsAsync();
                break;
            case "ROLLBACK":
                ExecuteWithSuppression(() => Store.Dispatch(new RestoreStateAction(committedSnapshot)));
                await InitDevToolsAsync();
                break;
            case "COMMIT":
                committedSnapshot = Store.GetStateSnapshot();
                await InitDevToolsAsync();
                break;
            case "IMPORT_STATE":
                string? importedStateJson = TryExtractImportedStateJson(message.Payload.Value);
                if (!string.IsNullOrWhiteSpace(importedStateJson))
                {
                    TryRestoreStateFromJson(importedStateJson);
                }

                await InitDevToolsAsync();
                break;
        }
    }

    private Task InitDevToolsAsync() =>
        devToolsConnected && storeEventsSubscription is { } subscription
            ? InitializeStateAsync(subscription)
            : Task.CompletedTask;

    private async Task<bool> InitializeStateAsync(
        IDisposable subscription
    )
    {
        if (!ReferenceEquals(subscription, storeEventsSubscription))
        {
            return false;
        }

        bool initialized = await Interop.InitAsync(CreateStatePayload(Store.GetStateSnapshot()));
        if (!ReferenceEquals(subscription, storeEventsSubscription))
        {
            return false;
        }

        devToolsConnected = initialized;
        return initialized;
    }

    private bool IsEnabled()
    {
        return Options.Enablement switch
        {
            ReservoirDevToolsEnablement.Always => true,
            ReservoirDevToolsEnablement.DevelopmentOnly => HostEnvironment?.IsDevelopment() == true,
            var _ => false,
        };
    }

    private void OnStoreEvent(
        StoreEventBase storeEvent
    )
    {
        if (suppressDevToolsUpdates)
        {
            return;
        }

        switch (storeEvent)
        {
            case ActionDispatchedEvent actionDispatched:
                // Don't report system actions to DevTools
                if (actionDispatched.Action is ISystemAction)
                {
                    return;
                }

                // Fire-and-forget is intentional for DevTools reporting.
                _ = SendToDevToolsAsync(actionDispatched.Action, actionDispatched.StateSnapshot);
                break;
            case StateRestoredEvent:
                // State was restored - DevTools will be re-initialized by the handler
                break;
        }
    }

    private async Task SendToDevToolsAsync(
        IAction action,
        IReadOnlyDictionary<string, object> stateSnapshot
    )
    {
        if (!await EnsureConnectedAsync())
        {
            return;
        }

        try
        {
            object actionPayload = CreateActionPayload(action);
            object statePayload = CreateStatePayload(stateSnapshot);
            await Interop.SendAsync(actionPayload, statePayload);
        }
        catch (JSException)
        {
            // Ignore JS interop failures to keep app running.
        }
        catch (InvalidOperationException)
        {
            // Ignore JS interop failures to keep app running.
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "JSON parsing failures should not crash the service")]
    private bool TryRestoreStateFromJson(
        string stateJson
    )
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(stateJson);
            return TryRestoreStateFromJsonDocument(document);
        }
        catch (JsonException)
        {
            // Ignore invalid payloads.
            return false;
        }
        catch (FormatException)
        {
            // Catch format-related parsing failures.
            return false;
        }
        catch (InvalidOperationException)
        {
            // Catch operation-related parsing failures.
            return false;
        }
    }

    private bool TryRestoreStateFromJsonDocument(
        JsonDocument document
    )
    {
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        IReadOnlyDictionary<string, object> currentSnapshot = Store.GetStateSnapshot();
        Dictionary<string, object> newStates = new(StringComparer.Ordinal);
        foreach (KeyValuePair<string, object> current in currentSnapshot)
        {
            if (!root.TryGetProperty(current.Key, out JsonElement element))
            {
                if (Options.IsStrictStateRehydrationEnabled)
                {
                    // Strict mode: reject if any feature is missing.
                    return false;
                }

                continue;
            }

            Type stateType = current.Value.GetType();
            object? deserialized = null;
            try
            {
                deserialized = element.Deserialize(stateType, Options.SerializerOptions);
            }
            catch (JsonException)
            {
                // Deserialization failed.
            }

            if (deserialized is null)
            {
                if (Options.IsStrictStateRehydrationEnabled)
                {
                    // Strict mode: reject if any feature fails deserialization.
                    return false;
                }

                continue;
            }

            newStates[current.Key] = deserialized;
        }

        ExecuteWithSuppression(() => Store.Dispatch(new RestoreStateAction(newStates)));
        return true;
    }

    private sealed record ReservoirDevToolsMessage(string? Type, JsonElement? Payload, string? State);

    /// <summary>
    ///     Observer that forwards store events to the service.
    /// </summary>
    private sealed class StoreEventObserver : IObserver<StoreEventBase>
    {
        public StoreEventObserver(
            ReduxDevToolsService service
        ) =>
            Service = service;

        private ReduxDevToolsService Service { get; }

        public void OnCompleted()
        {
            // Store was disposed.
        }

        public void OnError(
            Exception error
        )
        {
            // Errors in the event stream are unexpected.
        }

        public void OnNext(
            StoreEventBase value
        )
        {
            Service.OnStoreEvent(value);
        }
    }
}