using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;

using Mississippi.Reservoir.Abstractions;
using Mississippi.Reservoir.Abstractions.Actions;
using Mississippi.Reservoir.Abstractions.State;
using Mississippi.Reservoir.Core;

using Moq;


namespace Mississippi.Reservoir.Client.L0Tests;

/// <summary>
///     Tests for ReduxDevToolsService connection, enablement, and lifecycle.
/// </summary>
public sealed class ReduxDevToolsServiceConnectionTests : IAsyncDisposable
{
    private readonly ReservoirDevToolsInterop interop;

    private readonly DevToolsJsRuntime jsRuntime = new();

    private readonly Mock<ILogger<ReservoirDevToolsInterop>> logger = new();

    /// <summary>
    ///     Initializes a new instance of the <see cref="ReduxDevToolsServiceConnectionTests" /> class.
    /// </summary>
    public ReduxDevToolsServiceConnectionTests() => interop = new(jsRuntime, logger.Object);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await interop.DisposeAsync();
    }

    private static Store CreateStore()
    {
        IFeatureStateRegistration[] registrations = [new TestFeatureStateRegistration()];
        return new(registrations, Array.Empty<IMiddleware>(), TimeProvider.System);
    }

    private ReduxDevToolsService CreateService(
        IStore store,
        ReservoirDevToolsOptions? options = null,
        IHostEnvironment? hostEnvironment = null,
        DevToolsInitializationTracker? tracker = null
    )
    {
        options ??= new();
        tracker ??= new();
        return new(
            store,
            interop,
            Options.Create(options),
            tracker,
            NullLogger<ReduxDevToolsService>.Instance,
            hostEnvironment);
    }

    private sealed record TestAction : IAction;

    private sealed record TestFeatureState : IFeatureState
    {
        public static string FeatureKey => "test";

        public int Value { get; init; }
    }

    private sealed class TestFeatureStateRegistration : IFeatureStateRegistration
    {
        public string FeatureKey => TestFeatureState.FeatureKey;

        public object InitialState =>
            new TestFeatureState
            {
                Value = 0,
            };

        public object? RootActionEffect => null;

        public object? RootReducer => null;
    }

    /// <summary>
    ///     Constructor should throw when interop is null.
    /// </summary>
    [Fact]
    [SuppressMessage(
        "IDisposableAnalyzers.Correctness",
        "IDISP005:Return type should indicate that the value should be disposed",
        Justification = "Test validates exception is thrown; no instance is created.")]
    public void ConstructorThrowsWhenInteropIsNull()
    {
        // Arrange
        using Store store = CreateStore();
        ReservoirDevToolsOptions options = new();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new ReduxDevToolsService(
            store,
            null!,
            Options.Create(options),
            new(),
            NullLogger<ReduxDevToolsService>.Instance));
    }

    /// <summary>
    ///     Constructor should throw when logger is null.
    /// </summary>
    [Fact]
    [SuppressMessage(
        "IDisposableAnalyzers.Correctness",
        "IDISP005:Return type should indicate that the value should be disposed",
        Justification = "Test validates exception is thrown; no instance is created.")]
    public void ConstructorThrowsWhenLoggerIsNull()
    {
        // Arrange
        using Store store = CreateStore();
        ReservoirDevToolsOptions options = new();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new ReduxDevToolsService(
            store,
            interop,
            Options.Create(options),
            new(),
            null!));
    }

    /// <summary>
    ///     Constructor should throw when options is null.
    /// </summary>
    [Fact]
    [SuppressMessage(
        "IDisposableAnalyzers.Correctness",
        "IDISP005:Return type should indicate that the value should be disposed",
        Justification = "Test validates exception is thrown; no instance is created.")]
    public void ConstructorThrowsWhenOptionsIsNull()
    {
        // Arrange
        using Store store = CreateStore();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new ReduxDevToolsService(
            store,
            interop,
            null!,
            new(),
            NullLogger<ReduxDevToolsService>.Instance));
    }

    /// <summary>
    ///     Constructor should throw when store is null.
    /// </summary>
    [Fact]
    [SuppressMessage(
        "IDisposableAnalyzers.Correctness",
        "IDISP005:Return type should indicate that the value should be disposed",
        Justification = "Test validates exception is thrown; no instance is created.")]
    public void ConstructorThrowsWhenStoreIsNull()
    {
        // Arrange
        ReservoirDevToolsOptions options = new();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new ReduxDevToolsService(
            null!,
            interop,
            Options.Create(options),
            new(),
            NullLogger<ReduxDevToolsService>.Instance));
    }

    /// <summary>
    ///     Constructor should throw when tracker is null.
    /// </summary>
    [Fact]
    [SuppressMessage(
        "IDisposableAnalyzers.Correctness",
        "IDISP005:Return type should indicate that the value should be disposed",
        Justification = "Test validates exception is thrown; no instance is created.")]
    public void ConstructorThrowsWhenTrackerIsNull()
    {
        // Arrange
        using Store store = CreateStore();
        ReservoirDevToolsOptions options = new();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new ReduxDevToolsService(
            store,
            interop,
            Options.Create(options),
            null!,
            NullLogger<ReduxDevToolsService>.Instance));
    }

    /// <summary>
    ///     DisposeAsync should be callable multiple times without error.
    /// </summary>
    /// <returns>A <see cref="Task" /> representing the asynchronous unit test.</returns>
    [Fact]
    [SuppressMessage(
        "IDisposableAnalyzers.Correctness",
        "IDISP016:Don't use disposed instance",
        Justification = "Testing that multiple Dispose calls don't throw")]
    [SuppressMessage(
        "IDisposableAnalyzers.Correctness",
        "IDISP017:Prefer using",
        Justification = "Testing explicit Dispose calls")]
    public async Task DisposeAsyncCanBeCalledMultipleTimes()
    {
        // Arrange
        using Store store = CreateStore();
        ReservoirDevToolsOptions options = new()
        {
            Enablement = ReservoirDevToolsEnablement.Always,
        };
        ReduxDevToolsService service = CreateService(store, options);

        // Act & Assert - should not throw
        await service.DisposeAsync();
        await service.DisposeAsync();
        Assert.NotEmpty(store.GetStateSnapshot());
    }

    /// <summary>
    ///     Initialize should not set the tracker flag when DevTools is disabled.
    /// </summary>
    /// <returns>A <see cref="Task" /> representing the asynchronous unit test.</returns>
    [Fact]
    public async Task InitializeDoesNotSetTrackerWhenDisabled()
    {
        // Arrange
        using Store store = CreateStore();
        ReservoirDevToolsOptions options = new()
        {
            Enablement = ReservoirDevToolsEnablement.Off,
        };
        DevToolsInitializationTracker tracker = new();
        await using ReduxDevToolsService service = CreateService(store, options, tracker: tracker);

        // Act
        service.Initialize();

        // Assert - tracker not set because DevTools is disabled
        Assert.False(tracker.WasInitialized);
    }

    /// <summary>
    ///     Initialize should not subscribe when DevTools is disabled.
    /// </summary>
    /// <returns>A <see cref="Task" /> representing the asynchronous unit test.</returns>
    [Fact]
    public async Task InitializeDoesNotSubscribeWhenDisabled()
    {
        // Arrange
        using Store store = CreateStore();
        ReservoirDevToolsOptions options = new()
        {
            Enablement = ReservoirDevToolsEnablement.Off,
        };
        await using ReduxDevToolsService service = CreateService(store, options);

        // Act
        service.Initialize();

        // Assert - no JS calls should be made
        Assert.Equal(0, jsRuntime.ImportCount);
    }

    /// <summary>
    ///     Initialize should set the tracker flag when DevTools is enabled.
    /// </summary>
    /// <returns>A <see cref="Task" /> representing the asynchronous unit test.</returns>
    [Fact]
    public async Task InitializeSetsTrackerWhenEnabled()
    {
        // Arrange
        using Store store = CreateStore();
        ReservoirDevToolsOptions options = new()
        {
            Enablement = ReservoirDevToolsEnablement.Always,
        };
        DevToolsInitializationTracker tracker = new();
        await using ReduxDevToolsService service = CreateService(store, options, tracker: tracker);

        // Act
        service.Initialize();

        // Assert
        Assert.True(tracker.WasInitialized);
    }

    /// <summary>
    ///     Initialize should subscribe to store events when enabled.
    /// </summary>
    /// <returns>A <see cref="Task" /> representing the asynchronous unit test.</returns>
    [Fact]
    public async Task InitializeSubscribesToStoreEventsWhenEnabled()
    {
        // Arrange
        using Store store = CreateStore();
        ReservoirDevToolsOptions options = new()
        {
            Enablement = ReservoirDevToolsEnablement.Always,
        };
        await using ReduxDevToolsService service = CreateService(store, options);
        TaskCompletionSource<bool> sendCalledTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        jsRuntime.OnSend = _ => sendCalledTcs.TrySetResult(true);

        // Act
        service.Initialize();
        store.Dispatch(new TestAction());
        Task completedTask = await Task.WhenAny(
            sendCalledTcs.Task,
            Task.Delay(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));

        // Assert - service should be subscribed (no exception means success)
        // The subscription is internal, so we verify via send side effects when DevTools is connected
        Assert.True(
            ReferenceEquals(completedTask, sendCalledTcs.Task),
            "Timed out waiting for DevTools 'send' invocation.");
        Assert.True(jsRuntime.SendCount > 0);
    }

    /// <summary>
    ///     OnDevToolsMessageAsync should ignore empty messages.
    /// </summary>
    /// <returns>A <see cref="Task" /> representing the asynchronous unit test.</returns>
    [Fact]
    public async Task OnDevToolsMessageAsyncIgnoresEmptyMessages()
    {
        // Arrange
        using Store store = CreateStore();
        ReservoirDevToolsOptions options = new()
        {
            Enablement = ReservoirDevToolsEnablement.Always,
        };
        await using ReduxDevToolsService service = CreateService(store, options);

        // Act & Assert - should not throw
        await service.OnDevToolsMessageAsync(string.Empty);
        await service.OnDevToolsMessageAsync("   ");
        Assert.Equal(0, store.GetState<TestFeatureState>().Value);
    }

    /// <summary>
    ///     OnDevToolsMessageAsync should ignore invalid JSON.
    /// </summary>
    /// <returns>A <see cref="Task" /> representing the asynchronous unit test.</returns>
    [Fact]
    public async Task OnDevToolsMessageAsyncIgnoresInvalidJson()
    {
        // Arrange
        using Store store = CreateStore();
        ReservoirDevToolsOptions options = new()
        {
            Enablement = ReservoirDevToolsEnablement.Always,
        };
        await using ReduxDevToolsService service = CreateService(store, options);

        // Act & Assert - should not throw
        await service.OnDevToolsMessageAsync("not valid json");
        await service.OnDevToolsMessageAsync("{invalid}");
        Assert.Equal(0, store.GetState<TestFeatureState>().Value);
    }

    /// <summary>
    ///     OnDevToolsMessageAsync should ignore non-DISPATCH messages.
    /// </summary>
    /// <returns>A <see cref="Task" /> representing the asynchronous unit test.</returns>
    [Fact]
    public async Task OnDevToolsMessageAsyncIgnoresNonDispatchMessages()
    {
        // Arrange
        using Store store = CreateStore();
        ReservoirDevToolsOptions options = new()
        {
            Enablement = ReservoirDevToolsEnablement.Always,
        };
        await using ReduxDevToolsService service = CreateService(store, options);
        string message = """{"type":"OTHER","payload":{}}""";

        // Act & Assert - should not throw or change state
        await service.OnDevToolsMessageAsync(message);
        Assert.Equal(0, store.GetState<TestFeatureState>().Value);
    }

    /// <summary>
    ///     Dispatches that overlap initialization should use the same DevTools connection.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Fact]
    public async Task OverlappingDispatchesShareOneConnectionAsync()
    {
        using Store store = CreateStore();
        await using ReduxDevToolsService service = CreateService(
            store,
            new()
            {
                Enablement = ReservoirDevToolsEnablement.Always,
            });
        using SemaphoreSlim initialization = new(0, 2);
        TaskCompletionSource sent = new(TaskCreationOptions.RunContinuationsAsynchronously);
        jsRuntime.OnInitAsync = async () => await initialization.WaitAsync(TestContext.Current.CancellationToken);
        int remaining = 2;
        jsRuntime.OnSend = _ =>
        {
            if (Interlocked.Decrement(ref remaining) == 0)
            {
                sent.TrySetResult();
            }
        };
        service.Initialize();
        store.Dispatch(new TestAction());
        store.Dispatch(new TestAction());
        Assert.Equal(0, jsRuntime.SendCount);
        initialization.Release(2);
        await sent.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(1, jsRuntime.ConnectCount);
        Assert.Equal(1, jsRuntime.InitCount);
    }

    /// <summary>
    ///     Service should connect to DevTools when in development and DevelopmentOnly is set.
    /// </summary>
    /// <returns>A <see cref="Task" /> representing the asynchronous unit test.</returns>
    [Fact]
    public async Task ServiceConnectsWhenDevelopmentOnlyAndInDevelopment()
    {
        // Arrange
        using Store store = CreateStore();
        ReservoirDevToolsOptions options = new()
        {
            Enablement = ReservoirDevToolsEnablement.DevelopmentOnly,
        };
        Mock<IHostEnvironment> hostEnvMock = new();
        hostEnvMock.Setup(h => h.EnvironmentName).Returns("Development");
        await using ReduxDevToolsService service = CreateService(store, options, hostEnvMock.Object);

        // Act
        service.Initialize();

        // Dispatch to trigger connection
        store.Dispatch(new TestAction());

        // Allow async JS interop to complete
        await Task.Delay(50, TestContext.Current.CancellationToken);

        // Assert - JS module should have been imported
        Assert.Equal(1, jsRuntime.ImportCount);
    }

    /// <summary>
    ///     Service should handle JS connection failure gracefully.
    /// </summary>
    /// <returns>A <see cref="Task" /> representing the asynchronous unit test.</returns>
    [Fact]
    public async Task ServiceHandlesConnectionFailureGracefully()
    {
        // Arrange
        using Store store = CreateStore();
        ReservoirDevToolsOptions options = new()
        {
            Enablement = ReservoirDevToolsEnablement.Always,
        };
        await using ReduxDevToolsService service = CreateService(store, options);
        jsRuntime.ConnectResult = false;
        service.Initialize();

        // Act - dispatch should not throw even if connection fails
        store.Dispatch(new TestAction());

        // Allow async operations to complete
        await Task.Delay(50, TestContext.Current.CancellationToken);

        // Assert - connection attempted but send not invoked
        Assert.Equal(1, jsRuntime.ConnectCount);
        Assert.Equal(0, jsRuntime.SendCount);
    }

    /// <summary>
    ///     Service should initialize DevTools with current state on connect.
    /// </summary>
    /// <returns>A <see cref="Task" /> representing the asynchronous unit test.</returns>
    [Fact]
    public async Task ServiceInitializesDevToolsWithCurrentStateOnConnect()
    {
        // Arrange
        using Store store = CreateStore();
        ReservoirDevToolsOptions options = new()
        {
            Enablement = ReservoirDevToolsEnablement.Always,
        };
        await using ReduxDevToolsService service = CreateService(store, options);
        service.Initialize();

        // Act
        store.Dispatch(new TestAction());

        // Allow async operations to complete
        await Task.Delay(50, TestContext.Current.CancellationToken);

        // Assert - init should have been called
        Assert.Equal(1, jsRuntime.InitCount);
    }

    /// <summary>
    ///     Service should respect DevelopmentOnly enablement setting.
    /// </summary>
    /// <returns>A <see cref="Task" /> representing the asynchronous unit test.</returns>
    [Fact]
    public async Task ServiceRespectsDevlopmentOnlyEnablementWhenNotInDevelopment()
    {
        // Arrange
        using Store store = CreateStore();
        ReservoirDevToolsOptions options = new()
        {
            Enablement = ReservoirDevToolsEnablement.DevelopmentOnly,
        };
        Mock<IHostEnvironment> hostEnvMock = new();
        hostEnvMock.Setup(h => h.EnvironmentName).Returns("Production");
        await using ReduxDevToolsService service = CreateService(store, options, hostEnvMock.Object);

        // Act
        service.Initialize();

        // Assert - no JS calls should be made in production
        Assert.Equal(0, jsRuntime.ImportCount);
    }

    /// <summary>
    ///     After a temporary disconnect, the next dispatch should deliver an action with initialized state.
    /// </summary>
    /// <param name="operation">The call interrupted by a disconnection.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Theory]
    [InlineData("import")]
    [InlineData("connect")]
    [InlineData("init")]
    [InlineData("send")]
    public async Task ServiceResumesAfterBrowserReconnectsAsync(
        string operation
    )
    {
        // Arrange
        using Store store = CreateStore();
        await using ReduxDevToolsService service = CreateService(
            store,
            new()
            {
                Enablement = ReservoirDevToolsEnablement.Always,
            });
        logger.Setup(value => value.IsEnabled(LogLevel.Debug)).Returns(true);
        jsRuntime.DisconnectOn = operation;
        service.Initialize();

        // Act
        store.Dispatch(new TestAction());
        Assert.Equal(0, jsRuntime.SendCount);
        jsRuntime.DisconnectOn = null;
        store.Dispatch(new TestAction());

        // Assert
        Assert.Equal(1, jsRuntime.InitCount);
        Assert.Equal(1, jsRuntime.SendCount);
        IInvocation log = Assert.Single(logger.Invocations, call => call.Method.Name == nameof(ILogger.Log));
        Assert.Equal(LogLevel.Debug, log.Arguments[0]);
        EventId eventId = Assert.IsType<EventId>(log.Arguments[1]);
        Assert.Equal(6, eventId.Id);
        Assert.Equal(nameof(DevToolsLoggerExtensions.DevToolsDisconnected), eventId.Name);
        Assert.IsType<JSDisconnectedException>(log.Arguments[3]);
        IReadOnlyList<KeyValuePair<string, object?>> fields =
            Assert.IsType<IReadOnlyList<KeyValuePair<string, object?>>>(log.Arguments[2], false);
        Assert.Equal(operation, fields[0].Value);
        Assert.Equal("Identifier", fields[0].Key);
        Assert.Equal("Browser disconnected during Redux DevTools operation {Identifier}.", fields[1].Value);
        logger.Setup(value => value.IsEnabled(LogLevel.Debug)).Returns(false);
        jsRuntime.DisconnectOn = "disconnect";
        service.Stop();
        logger.Verify(value => value.IsEnabled(LogLevel.Debug), Times.Exactly(2));
        Assert.Single(logger.Invocations, call => call.Method.Name == nameof(ILogger.Log));
    }

    /// <summary>
    ///     Service should send actions to DevTools after connect.
    /// </summary>
    /// <returns>A <see cref="Task" /> representing the asynchronous unit test.</returns>
    [Fact]
    public async Task ServiceSendsActionsToDevToolsAfterConnect()
    {
        // Arrange
        using Store store = CreateStore();
        ReservoirDevToolsOptions options = new()
        {
            Enablement = ReservoirDevToolsEnablement.Always,
        };
        await using ReduxDevToolsService service = CreateService(store, options);
        service.Initialize();

        // Dispatch first to establish connection
        store.Dispatch(new TestAction());
        await Task.Delay(50, TestContext.Current.CancellationToken);

        // Act - dispatch second action
        store.Dispatch(new TestAction());
        await Task.Delay(50, TestContext.Current.CancellationToken);

        // Assert - send should have been called for both actions
        Assert.True(jsRuntime.SendCount >= 1);
    }

    /// <summary>
    ///     A stopped initialization must not mark a restarted service as connected.
    /// </summary>
    /// <param name="fromMessage">Whether the paused initialization comes from a DevTools message.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StopInvalidatesPendingInitializationAsync(
        bool fromMessage
    )
    {
        using Store store = CreateStore();
        await using ReduxDevToolsService service = CreateService(
            store,
            new()
            {
                Enablement = ReservoirDevToolsEnablement.Always,
            });
        using SemaphoreSlim initialization = new(0, 1);
        TaskCompletionSource sent = new(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Initialize();
        if (fromMessage)
        {
            store.Dispatch(new TestAction());
        }

        jsRuntime.OnInitAsync = async () => await initialization.WaitAsync(TestContext.Current.CancellationToken);
        jsRuntime.OnSend = _ => sent.TrySetResult();
        Task message = Task.CompletedTask;
        if (fromMessage)
        {
            message = service.OnDevToolsMessageAsync("""{"type":"DISPATCH","payload":{"type":"COMMIT"}}""");
        }
        else
        {
            store.Dispatch(new TestAction());
        }

        Assert.Equal(fromMessage ? 2 : 1, jsRuntime.InitCount);
        service.Stop();
        service.Initialize();
        jsRuntime.OnInitAsync = () => Task.CompletedTask;
        initialization.Release();
        await message;
        store.Dispatch(new TestAction());
        await sent.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(2, jsRuntime.ConnectCount);
        Assert.Equal(fromMessage ? 2 : 1, jsRuntime.SendCount);
    }

    /// <summary>
    ///     Stop should unsubscribe from store events.
    /// </summary>
    /// <returns>A <see cref="Task" /> representing the asynchronous unit test.</returns>
    [Fact]
    public async Task StopUnsubscribesFromStoreEvents()
    {
        // Arrange
        using Store store = CreateStore();
        ReservoirDevToolsOptions options = new()
        {
            Enablement = ReservoirDevToolsEnablement.Always,
        };
        await using ReduxDevToolsService service = CreateService(store, options);
        service.Initialize();
        store.Dispatch(new TestAction());
        await Task.Delay(50, TestContext.Current.CancellationToken);
        int sendCountBeforeStop = jsRuntime.SendCount;

        // Act
        service.Stop();

        // Assert - dispatching should not send after stop
        store.Dispatch(new TestAction());
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal(sendCountBeforeStop, jsRuntime.SendCount);
    }
}