using System;
using System.Linq;

using Bunit;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;

using Mississippi.Inlet.Client.Abstractions;
using Mississippi.Inlet.Client.SignalRConnection;
using Mississippi.Refraction.Client.Infrastructure.Theming;

using MississippiSamples.Spring.Client.Features.ThemePreferences;

using Moq;


namespace MississippiSamples.Spring.Client.L0Tests.Components.Templates;

/// <summary>
///     Tests the Spring layout's store integration.
/// </summary>
public sealed class MainLayoutTests : BunitContext
{
    /// <summary>
    ///     The layout dispatches connection setup, rerenders from theme state, and disposes its subscription.
    /// </summary>
    [Fact]
    public void LayoutIntegratesWithThemeStore()
    {
        using TrackingInletStore store = new();
        Services.AddSingleton<IInletStore>(store);
        using IDisposable documentThemeInterop = JSInterop.SetupVoid(
            "document.documentElement.setAttribute",
            _ => true);
        using (IRenderedComponent<MainLayout> cut = Render<MainLayout>())
        {
            Assert.Contains(store.Actions, action => action is RequestSignalRConnectionAction);
            Assert.Equal(1, store.ActiveSubscriptions);
            Assert.Equal("dark", cut.Find("[data-rf-theme]").GetAttribute("data-rf-theme"));
            int initialThemeSyncCount = JSInterop.Invocations.Count(invocation =>
                invocation.Identifier == "document.documentElement.setAttribute");
            Assert.Contains(
                JSInterop.Invocations,
                invocation => (invocation.Identifier == "document.documentElement.setAttribute") &&
                              (invocation.Arguments.Count == 2) &&
                              Equals(invocation.Arguments[0], "data-rf-theme") &&
                              Equals(invocation.Arguments[1], "dark"));
            store.Dispatch(new RequestSignalRConnectionAction());
            Assert.Equal(
                initialThemeSyncCount,
                JSInterop.Invocations.Count(invocation =>
                    invocation.Identifier == "document.documentElement.setAttribute"));
            cut.FindAll("button")
                .Single(button => button.TextContent.Contains("Light", StringComparison.Ordinal))
                .Click();
            Assert.Contains(store.Actions, action => action is SetThemeModeAction { Mode: RefractionThemeMode.Light });
            Assert.Equal(RefractionThemeMode.Light, store.ThemeMode);
            Assert.Equal("light", cut.Find("[data-rf-theme]").GetAttribute("data-rf-theme"));
            Assert.Contains(
                JSInterop.Invocations,
                invocation => (invocation.Identifier == "document.documentElement.setAttribute") &&
                              (invocation.Arguments.Count == 2) &&
                              Equals(invocation.Arguments[0], "data-rf-theme") &&
                              Equals(invocation.Arguments[1], "light"));
            cut.FindAll("button")
                .Single(button => button.TextContent.Contains("High contrast", StringComparison.Ordinal))
                .Click();
            Assert.Equal(RefractionThemeMode.HighContrast, store.ThemeMode);
            Assert.Equal("high-contrast", cut.Find("[data-rf-theme]").GetAttribute("data-rf-theme"));
            Assert.Contains(
                JSInterop.Invocations,
                invocation => (invocation.Identifier == "document.documentElement.setAttribute") &&
                              (invocation.Arguments.Count == 2) &&
                              Equals(invocation.Arguments[0], "data-rf-theme") &&
                              Equals(invocation.Arguments[1], "high-contrast"));
            cut.Instance.Dispose();
        }

        Assert.Equal(0, store.ActiveSubscriptions);
    }

    /// <summary>
    ///     The layout should retry an unapplied theme on the next render after a disconnection.
    /// </summary>
    [Fact]
    public void LayoutRetriesDocumentThemeAfterDisconnection()
    {
        const string setAttribute = "document.documentElement.setAttribute";
        using TrackingInletStore store = new();
        Services.AddSingleton<IInletStore>(store);
        Mock<ILogger> logger = new();
        logger.Setup(value => value.IsEnabled(LogLevel.Debug)).Returns(true);
        Mock<ILoggerFactory> factory = new();
        factory.Setup(value => value.CreateLogger(It.IsAny<string>())).Returns(NullLogger.Instance);
        factory.Setup(value => value.CreateLogger(typeof(MainLayout).FullName!)).Returns(logger.Object);
        Services.AddSingleton(factory.Object);
        bool disconnected = true;
        using JSRuntimeInvocationHandler failed = JSInterop.SetupVoid(setAttribute, _ => disconnected)
            .SetException(new JSDisconnectedException("Browser disconnected."));
        using JSRuntimeInvocationHandler succeeded = JSInterop.SetupVoid(setAttribute, _ => !disconnected)
            .SetVoidResult();
        using IRenderedComponent<MainLayout> cut = Render<MainLayout>();
        Assert.Single(failed.Invocations);
        IInvocation log = Assert.Single(logger.Invocations, call => call.Method.Name == nameof(ILogger.Log));
        Assert.Equal(LogLevel.Debug, log.Arguments[0]);
        EventId eventId = Assert.IsType<EventId>(log.Arguments[1]);
        Assert.Equal(1, eventId.Id);
        Assert.Equal(nameof(MainLayoutLoggerExtensions.DocumentThemeDisconnected), eventId.Name);
        Assert.Equal("Browser disconnected while applying the document theme.", log.Arguments[2]?.ToString());
        Assert.IsType<JSDisconnectedException>(log.Arguments[3]);
        Assert.Equal("dark", cut.Find("[data-rf-theme]").GetAttribute("data-rf-theme"));
        disconnected = false;
        cut.Render();
        JSRuntimeInvocation retry = Assert.Single(succeeded.Invocations);
        Assert.Equal("data-rf-theme", retry.Arguments[0]);
        Assert.Equal("dark", retry.Arguments[1]);
        cut.Render();
        Assert.Single(succeeded.Invocations);
    }
}