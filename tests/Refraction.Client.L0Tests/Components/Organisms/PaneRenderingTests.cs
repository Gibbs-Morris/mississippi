using System.Collections.Generic;
using System.Threading.Tasks;

using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Mississippi.Refraction.Client.Components.Organisms;


namespace MississippiTests.Refraction.Client.L0Tests.Components.Organisms;

/// <summary>
///     Verifies standalone rendering of <see cref="Pane" />.
/// </summary>
public sealed class PaneRenderingTests
{
    /// <summary>
    ///     A pane renders its heading and content without application services.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Fact]
    public async Task PaneRendersWithAnEmptyServiceCollectionAsync()
    {
        // Arrange
        await using ServiceProvider provider = new ServiceCollection().BuildServiceProvider();
        await using HtmlRenderer renderer = new(provider, NullLoggerFactory.Instance);
        RenderFragment content = builder => builder.AddContent(0, "Ready to ship.");
        ParameterView parameters = ParameterView.FromDictionary(
            new Dictionary<string, object?>
            {
                [nameof(Pane.Title)] = "Order status",
                [nameof(Pane.ChildContent)] = content,
            });

        // Act
        HtmlRootComponent component = await renderer.Dispatcher.InvokeAsync(() =>
            renderer.RenderComponentAsync<Pane>(parameters));
        string html = await renderer.Dispatcher.InvokeAsync(component.ToHtmlString);

        // Assert
        HtmlParser parser = new();
        using IHtmlDocument document = await parser.ParseDocumentAsync(html, TestContext.Current.CancellationToken);
        Assert.Equal("Order status", document.QuerySelector("h2")?.TextContent);
        Assert.Equal("Ready to ship.", document.QuerySelector(".rf-pane__content")?.TextContent);
    }
}