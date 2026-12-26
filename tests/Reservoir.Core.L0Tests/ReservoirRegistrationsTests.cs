using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Mississippi.Reservoir.Abstractions;
using Mississippi.Reservoir.Abstractions.Actions;
using Mississippi.Reservoir.Abstractions.State;

using Moq;


namespace Mississippi.Reservoir.Core.L0Tests;

/// <summary>
///     Tests for <see cref="ReservoirRegistrations" />.
/// </summary>
public sealed class ReservoirRegistrationsTests
{
    private static TestFeatureState AppendA(
        TestFeatureState state,
        TestAction action
    ) =>
        state with
        {
            Text = state.Text + "A",
        };

    private static TestFeatureState AppendB(
        TestFeatureState state,
        TestAction action
    ) =>
        state with
        {
            Text = state.Text + "B",
        };

    private static void AssertRootRegistrationIsRejected(
        Action<IReservoirBuilder> register
    )
    {
        ServiceCollection services = [];
        IReservoirBuilder builder = services.AddReservoir();
        ServiceDescriptor[] original = services.ToArray();
        IReservoirFeatureBuilder<TestFeatureState>? captured = null;
        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
            builder.AddFeatureState<TestFeatureState>(feature =>
            {
                captured = feature;
                register(builder);
            }));
        Assert.Contains("feature callback", exception.Message, StringComparison.Ordinal);
        Assert.Equal(original, services);
        Assert.NotNull(captured);
        Assert.True(captured.Services.IsReadOnly);
        builder.AddFeatureState<TestFeatureState>(feature => feature.AddActionEffect<TestActionEffect>());
        using ServiceProvider provider = services.BuildServiceProvider();
        Assert.Single(provider.GetServices<IActionEffect<TestFeatureState>>());
    }

    private static void AssertTransient<TReducer>(
        ServiceProvider provider
    )
        where TReducer : class
    {
        TReducer[] first = [.. provider.GetServices<TReducer>()];
        TReducer[] second = [.. provider.GetServices<TReducer>()];
        Assert.Equal(first.Length, second.Length);
        Assert.All(second, (reducer, index) => Assert.NotSame(first[index], reducer));
    }

    private sealed class ExistingMarker : IMarker;

    /// <summary>
    ///     Marker service used to verify advanced service-list mutations.
    /// </summary>
    private interface IMarker;

    private sealed class InsertedMarker : IMarker;

    /// <summary>
    ///     Replacement time provider used to verify service replacement behavior.
    /// </summary>
    private sealed class ReplacementTimeProvider : TimeProvider;

    /// <summary>
    ///     Test action for unit tests.
    /// </summary>
    private sealed record TestAction : IAction;

    /// <summary>
    ///     Test action effect implementation.
    /// </summary>
    private sealed class TestActionEffect : IActionEffect<TestFeatureState>
    {
        /// <inheritdoc />
        public bool CanHandle(
            IAction action
        ) =>
            action is TestAction;

#pragma warning disable CS1998 // Async method lacks 'await' operators
        /// <inheritdoc />
        public async IAsyncEnumerable<IAction> HandleAsync(
            IAction action,
            TestFeatureState currentState,
            [EnumeratorCancellation] CancellationToken cancellationToken
        )
        {
            yield break;
        }
#pragma warning restore CS1998
    }

    /// <summary>
    ///     Test reducer implementation.
    /// </summary>
    private sealed class TestActionReducer : ActionReducerBase<TestAction, TestFeatureState>
    {
        /// <inheritdoc />
        public override TestFeatureState Reduce(
            TestFeatureState state,
            TestAction action
        ) =>
            state with
            {
                Counter = state.Counter + 1,
                Text = state.Text + "C",
            };
    }

    /// <summary>
    ///     Test feature state for unit tests.
    /// </summary>
    private sealed record TestFeatureState : IFeatureState
    {
        /// <inheritdoc />
        public static string FeatureKey => "test-feature";

        /// <summary>
        ///     Gets the counter.
        /// </summary>
        public int Counter { get; init; }

        /// <summary>
        ///     Gets the trace of applied reducers.
        /// </summary>
        public string Text { get; init; } = string.Empty;
    }

    /// <summary>
    ///     Test middleware implementation.
    /// </summary>
    private sealed class TestMiddleware : IMiddleware
    {
        /// <inheritdoc />
        public void Invoke(
            IAction action,
            Action<IAction> nextAction
        ) =>
            nextAction(action);
    }

    /// <summary>
    ///     AddActionEffect should register feature-scoped action effect in DI.
    /// </summary>
    [Fact]
    public void AddActionEffectRegistersFeatureScopedEffectInDI()
    {
        // Arrange
        ServiceCollection services = [];
        IReservoirBuilder builder = services.AddReservoir();

        // Act
        builder.AddFeatureState<TestFeatureState>(feature => feature.AddActionEffect<TestActionEffect>());
        using ServiceProvider provider = services.BuildServiceProvider();
        IEnumerable<IActionEffect<TestFeatureState>> effects = provider.GetServices<IActionEffect<TestFeatureState>>();

        // Assert
        Assert.Single(effects);
    }

    /// <summary>
    ///     AddFeatureState with callback should configure reducers and effects through the builder.
    /// </summary>
    [Fact]
    public void AddFeatureStateWithCallbackConfiguresReducersAndEffects()
    {
        // Arrange
        ServiceCollection services = [];
        IReservoirBuilder builder = services.AddReservoir();

        // Act
        builder.AddFeatureState<TestFeatureState>(feature => feature.AddReducer<TestAction>(static (state, _) =>
                state with
                {
                    Counter = state.Counter + 1,
                })
            .AddActionEffect<TestActionEffect>());
        using ServiceProvider provider = services.BuildServiceProvider();

        // Assert
        Assert.NotNull(provider.GetService<IActionReducer<TestFeatureState>>());
        Assert.Single(provider.GetServices<IActionEffect<TestFeatureState>>());
        Assert.NotNull(provider.GetService<IFeatureStateRegistration>());
    }

    /// <summary>
    ///     AddFeatureState with callback should leave services unchanged when configuration throws.
    /// </summary>
    [Fact]
    public void AddFeatureStateWithCallbackDoesNotMutateServicesWhenConfigurationThrows()
    {
        // Arrange
        ServiceCollection services = [];
        IReservoirBuilder builder = services.AddReservoir();
        int baselineCount = services.Count;

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => builder.AddFeatureState<TestFeatureState>(feature =>
        {
            feature.AddReducer<TestAction>(static (state, _) => state with
            {
                Counter = state.Counter + 1,
            });
            throw new InvalidOperationException("Boom");
        }));
        Assert.Equal(baselineCount, services.Count);
        using ServiceProvider provider = services.BuildServiceProvider();
        Assert.Empty(provider.GetServices<IActionReducer<TestFeatureState>>());
        Assert.Empty(provider.GetServices<IFeatureStateRegistration>());
        Assert.Null(provider.GetService<IRootReducer<TestFeatureState>>());
    }

    /// <summary>
    ///     AddFeatureState with callback should preserve advanced service mutations when configuration succeeds.
    /// </summary>
    [Fact]
    public void AddFeatureStateWithCallbackPreservesAdvancedServiceMutations()
    {
        // Arrange
        ServiceCollection services = [];
        TimeProvider replacementTimeProvider = new ReplacementTimeProvider();
        services.AddSingleton<IMarker, ExistingMarker>();
        IReservoirBuilder builder = services.AddReservoir();

        // Act
        builder.AddFeatureState<TestFeatureState>(feature =>
        {
            ServiceDescriptor existingMarkerDescriptor = feature.Services.Single(descriptor =>
                (descriptor.ServiceType == typeof(IMarker)) &&
                (descriptor.ImplementationType == typeof(ExistingMarker)));
            feature.Services.Remove(existingMarkerDescriptor);
            feature.Services.Insert(0, ServiceDescriptor.Singleton<IMarker, InsertedMarker>());
            feature.Services.Replace(ServiceDescriptor.Singleton(replacementTimeProvider));
        });
        using ServiceProvider provider = services.BuildServiceProvider();

        // Assert
        Assert.Same(replacementTimeProvider, provider.GetRequiredService<TimeProvider>());
        IMarker[] markers = [.. provider.GetServices<IMarker>()];
        IMarker item = Assert.Single(markers);
        Assert.IsType<InsertedMarker>(item);
    }

    /// <summary>
    ///     AddMiddleware should register middleware in DI.
    /// </summary>
    [Fact]
    public void AddMiddlewareRegistersMiddlewareInDI()
    {
        // Arrange
        ServiceCollection services = [];
        IReservoirBuilder builder = services.AddReservoir();

        // Act
        builder.AddMiddleware<TestMiddleware>();
        using ServiceProvider provider = services.BuildServiceProvider();
        IEnumerable<IMiddleware> middlewares = provider.GetServices<IMiddleware>();

        // Assert
        Assert.Single(middlewares);
    }

    /// <summary>
    ///     Each registration should retain its callback in both reducer collections and in the root.
    /// </summary>
    /// <param name="order">The callbacks to register, in order.</param>
    [Theory]
    [InlineData("A")]
    [InlineData("AB")]
    [InlineData("BA")]
    [InlineData("AA")]
    public void AddReducerAppliesEachDelegateOnceInRegistrationOrder(
        string order
    )
    {
        ServiceCollection services = [];
        services.AddReservoir()
            .AddFeatureState<TestFeatureState>(feature =>
            {
                foreach (char label in order)
                {
                    feature.AddReducer<TestAction>(label == 'A' ? AppendA : AppendB);
                }
            });
        using ServiceProvider provider = services.BuildServiceProvider();
        TestFeatureState initial = new();
        TestAction action = new();
        string[] expected = [.. order.Select(label => label.ToString())];
        IEnumerable<IActionReducer<TestAction, TestFeatureState>> typed =
            provider.GetServices<IActionReducer<TestAction, TestFeatureState>>();
        IEnumerable<IActionReducer<TestFeatureState>>
            untyped = provider.GetServices<IActionReducer<TestFeatureState>>();
        IEnumerable<DelegateActionReducer<TestAction, TestFeatureState>> concrete =
            provider.GetServices<DelegateActionReducer<TestAction, TestFeatureState>>();
        IRootReducer<TestFeatureState> root = provider.GetRequiredService<IRootReducer<TestFeatureState>>();
        Assert.Multiple(
            () => Assert.Equal(order, root.Reduce(initial, action).Text),
            () => Assert.Equal(expected, typed.Select(reducer => reducer.Reduce(initial, action).Text)),
            () => Assert.Equal(
                expected,
                untyped.Select(reducer =>
                {
                    Assert.True(reducer.TryReduce(initial, action, out TestFeatureState result));
                    return result.Text;
                })),
            () => Assert.Equal(expected, concrete.Select(reducer => reducer.Reduce(initial, action).Text)));
        Assert.Same(initial, root.Reduce(initial, Mock.Of<IAction>()));
    }

    /// <summary>
    ///     Each resolution should create fresh wrappers and reduce the supplied state.
    /// </summary>
    [Fact]
    public void AddReducerCreatesFreshDelegateReducersOnEachResolution()
    {
        ServiceCollection services = [];
        services.AddReservoir()
            .AddFeatureState<TestFeatureState>(feature =>
                feature.AddReducer<TestAction>(AppendA).AddReducer<TestAction>(AppendB));
        using ServiceProvider provider = services.BuildServiceProvider();
        TestAction action = new();
        IRootReducer<TestFeatureState> first = provider.GetRequiredService<IRootReducer<TestFeatureState>>();
        Assert.Equal("AB", first.Reduce(new(), action).Text);
        IRootReducer<TestFeatureState> second = provider.GetRequiredService<IRootReducer<TestFeatureState>>();
        Assert.NotSame(first, second);
        Assert.Equal(
            "startAB",
            second.Reduce(
                    new()
                    {
                        Text = "start",
                    },
                    action)
                .Text);
        AssertTransient<IActionReducer<TestAction, TestFeatureState>>(provider);
        AssertTransient<IActionReducer<TestFeatureState>>(provider);
        AssertTransient<DelegateActionReducer<TestAction, TestFeatureState>>(provider);
    }

    /// <summary>
    ///     Delegate and class reducers should share one registration order.
    /// </summary>
    [Fact]
    public void AddReducerPreservesOrderAcrossDelegateAndClassRegistrations()
    {
        ServiceCollection services = [];
        services.AddReservoir()
            .AddFeatureState<TestFeatureState>(feature =>
                feature.AddReducer<TestAction>(AppendA)
                    .AddReducer<TestAction, TestActionReducer>()
                    .AddReducer<TestAction>(AppendB));
        using ServiceProvider provider = services.BuildServiceProvider();
        IRootReducer<TestFeatureState> root = provider.GetRequiredService<IRootReducer<TestFeatureState>>();
        Assert.Equal("ACB", root.Reduce(new(), new TestAction()).Text);
    }

    /// <summary>
    ///     AddReducer with delegate should register reducer in DI.
    /// </summary>
    [Fact]
    public void AddReducerWithDelegateRegistersReducerInDI()
    {
        // Arrange
        ServiceCollection services = [];
        IReservoirBuilder builder = services.AddReservoir();

        // Act
        builder.AddFeatureState<TestFeatureState>(feature => feature.AddReducer<TestAction>((state, _) => state with
        {
            Counter = state.Counter + 1,
        }));
        using ServiceProvider provider = services.BuildServiceProvider();
        IActionReducer<TestFeatureState>? reducer = provider.GetService<IActionReducer<TestFeatureState>>();

        // Assert
        Assert.NotNull(reducer);
    }

    /// <summary>
    ///     AddReducer with null delegate should throw ArgumentNullException.
    /// </summary>
    [Fact]
    public void AddReducerWithNullDelegateThrowsArgumentNullException()
    {
        // Arrange
        ServiceCollection services = [];
        IReservoirBuilder builder = services.AddReservoir();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => builder.AddFeatureState<TestFeatureState>(feature =>
            feature.AddReducer<TestAction>(null!)));
    }

    /// <summary>
    ///     AddReducer with type should register reducer in DI.
    /// </summary>
    [Fact]
    public void AddReducerWithTypeRegistersReducerInDI()
    {
        // Arrange
        ServiceCollection services = [];
        IReservoirBuilder builder = services.AddReservoir();

        // Act
        builder.AddFeatureState<TestFeatureState>(feature => feature.AddReducer<TestAction, TestActionReducer>());
        using ServiceProvider provider = services.BuildServiceProvider();
        IActionReducer<TestFeatureState>? reducer = provider.GetService<IActionReducer<TestFeatureState>>();
        IActionReducer<TestAction, TestFeatureState>? typedReducer =
            provider.GetService<IActionReducer<TestAction, TestFeatureState>>();

        // Assert
        Assert.NotNull(reducer);
        Assert.NotNull(typedReducer);
    }

    /// <summary>
    ///     AddReservoir should not replace existing IStore registration.
    /// </summary>
    [Fact]
    public void AddReservoirDoesNotReplaceExistingRegistration()
    {
        // Arrange
        ServiceCollection services = [];
        _ = services.AddReservoir(); // First registration

        // Act
        _ = services.AddReservoir(); // Second registration should not replace
        ServiceDescriptor[] descriptors = [.. services];
        int storeCount = descriptors.Count(d => d.ServiceType == typeof(IStore));

        // Assert
        Assert.Equal(1, storeCount);
    }

    /// <summary>
    ///     AddReservoir should register IStore as scoped.
    /// </summary>
    [Fact]
    public void AddReservoirRegistersIStoreAsScoped()
    {
        // Arrange
        ServiceCollection services = [];

        // Act
        IReservoirBuilder builder = services.AddReservoir();
        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        IStore store1 = scope.ServiceProvider.GetRequiredService<IStore>();
        IStore store2 = scope.ServiceProvider.GetRequiredService<IStore>();

        // Assert
        Assert.Same(services, builder.Services);
        Assert.Same(store1, store2);
    }

    /// <summary>
    ///     AddReservoir should throw ArgumentNullException when services is null.
    /// </summary>
    [Fact]
    public void AddReservoirWithNullServicesThrowsArgumentNullException()
    {
        // Arrange
        IServiceCollection? services = null;

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => services!.AddReservoir());
    }

    /// <summary>
    ///     AddRootReducer should register root reducer in DI.
    /// </summary>
    [Fact]
    public void AddRootReducerRegistersRootReducerInDI()
    {
        // Arrange
        ServiceCollection services = [];
        IReservoirBuilder builder = services.AddReservoir();

        // Act
        builder.AddFeatureState<TestFeatureState>(feature => feature.AddReducer<TestAction, TestActionReducer>());
        using ServiceProvider provider = services.BuildServiceProvider();
        IRootReducer<TestFeatureState>? rootReducer = provider.GetService<IRootReducer<TestFeatureState>>();

        // Assert
        Assert.NotNull(rootReducer);
    }

    /// <summary>
    ///     A failed feature callback closes its staged builder while the parent remains usable.
    /// </summary>
    [Fact]
    public void FailedFeatureCallbackClosesCapturedScopeAndPermitsRetry()
    {
        ServiceCollection services = [];
        IReservoirBuilder builder = services.AddReservoir();
        IReservoirFeatureBuilder<TestFeatureState>? captured = null;
        Assert.Throws<InvalidOperationException>(() => builder.AddFeatureState<TestFeatureState>(feature =>
        {
            captured = feature;
            throw new InvalidOperationException("Configuration failed.");
        }));
        Assert.NotNull(captured);
        Assert.True(captured.Services.IsReadOnly);
        Assert.Throws<InvalidOperationException>(() => captured.AddActionEffect<TestActionEffect>());
        builder.AddFeatureState<TestFeatureState>(feature => feature.AddActionEffect<TestActionEffect>());
        using ServiceProvider provider = services.BuildServiceProvider();
        Assert.Single(provider.GetServices<IActionEffect<TestFeatureState>>());
    }

    /// <summary>
    ///     Direct parent mutations are reported without overwriting the newly added registration.
    /// </summary>
    [Fact]
    public void FeatureCallbackParentMutationIsRejectedWithoutLosingIt()
    {
        ServiceCollection services = [];
        IReservoirBuilder builder = services.AddReservoir();
        ServiceDescriptor[] original = services.ToArray();
        ServiceDescriptor added = ServiceDescriptor.Singleton(TimeProvider.System);
        Assert.Throws<InvalidOperationException>(() =>
            builder.AddFeatureState<TestFeatureState>(_ => ((IServiceCollection)services).Add(added)));
        Assert.Equal(original.Append(added), services);
    }

    /// <summary>
    ///     Nested root feature callbacks are rejected before invoking their application code.
    /// </summary>
    [Fact]
    public void FeatureCallbackRejectsNestedRootCallback()
    {
        bool invoked = false;
        AssertRootRegistrationIsRejected(builder => builder.AddFeatureState<TestFeatureState>(_ => invoked = true));
        Assert.False(invoked);
    }

    /// <summary>
    ///     Root feature registration is rejected while a feature scope is active.
    /// </summary>
    [Fact]
    public void FeatureCallbackRejectsRootFeatureRegistration() =>
        AssertRootRegistrationIsRejected(builder => builder.AddFeatureState<TestFeatureState>());

    /// <summary>
    ///     Root middleware registration is rejected while a feature scope is active.
    /// </summary>
    [Fact]
    public void FeatureCallbackRejectsRootMiddlewareRegistration() =>
        AssertRootRegistrationIsRejected(builder => builder.AddMiddleware<TestMiddleware>());

    /// <summary>
    ///     A completed Reservoir builder also rejects middleware registration.
    /// </summary>
    [Fact]
    public void ReadOnlyReservoirRejectsMiddlewareRegistration()
    {
        ServiceCollection services = [];
        IReservoirBuilder builder = services.AddReservoir();
        services.MakeReadOnly();
        Assert.Throws<InvalidOperationException>(() => builder.AddMiddleware<TestMiddleware>());
    }

    /// <summary>
    ///     Typed delegates should run before a fallback even when the fallback was registered first.
    /// </summary>
    [Fact]
    public void RootReducerAppliesTypedDelegatesBeforeFallback()
    {
        TestAction action = new();
        Mock<IActionReducer<string>> fallback = new();
        string result = "ABF";
        fallback.Setup(reducer => reducer.TryReduce("AB", action, out result)).Returns(true);
        RootReducer<string> root = new(
        [
            fallback.Object,
            new DelegateActionReducer<TestAction, string>(static (state, _) => state + "A"),
            new DelegateActionReducer<TestAction, string>(static (state, _) => state + "B"),
        ]);
        Assert.Equal(result, root.Reduce(string.Empty, action));
    }
}