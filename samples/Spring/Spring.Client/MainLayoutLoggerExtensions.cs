using System;

using Microsoft.Extensions.Logging;


namespace MississippiSamples.Spring.Client;

/// <summary>
///     Logs document theme synchronization failures in the Spring layout.
/// </summary>
internal static partial class MainLayoutLoggerExtensions
{
    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Debug,
        Message = "Browser disconnected while applying the document theme.")]
    public static partial void DocumentThemeDisconnected(
        this ILogger logger,
        Exception exception
    );
}