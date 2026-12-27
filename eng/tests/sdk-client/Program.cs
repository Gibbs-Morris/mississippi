using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;

using Mississippi.Common.Abstractions.Mapping;
using Mississippi.Reservoir.Abstractions;
using Mississippi.Reservoir.Abstractions.State;
using Mississippi.Reservoir.Core;

using MississippiTests.Sdk.Client.L0Tests;

using TestApp.Client.Features.OrderAggregate;
using TestApp.Client.Features.OrderAggregate.Actions;
using TestApp.Client.Features.OrderAggregate.Dtos;
using TestApp.Client.Features.OrderAggregate.State;


namespace TestApp.Client;

internal static class Program
{
    private static async Task Main(
        string[] args
    )
    {
        using ZipArchive archive = ZipFile.OpenRead(args[0]);
        ClientPackageInspector.VerifyArchive(archive.Entries.Select(entry => entry.FullName));
        ClientPackageInspector.VerifyCompilerInputs(await File.ReadAllLinesAsync(args[1]), args[3], true);
        ClientPackageInspector.VerifyCompilerInputs(await File.ReadAllLinesAsync(args[2]), args[3], false);
        Console.WriteLine(typeof(Features.OrderAggregate.Dtos.CreateOrderRequestDto).FullName);

        using OrderHandler handler = new();
        using HttpClient http = new(handler) { BaseAddress = new Uri("https://order.invalid/") };
        ServiceCollection services = new();
        services.AddSingleton(http);
        services.AddReservoir().AddOrderAggregateFeature();
        await using ServiceProvider provider = services.BuildServiceProvider(validateScopes: true);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IServiceProvider source = scope.ServiceProvider;
        IFeatureStateRegistration feature = source.GetServices<IFeatureStateRegistration>().Single();
        CreateOrderAction action = new("A17", "Book");
        if (feature.FeatureKey != "orderAggregate" || feature.InitialState is not OrderAggregateState state
            || feature.RootActionEffect is not IRootActionEffect<OrderAggregateState> { EffectCount: 1 } effect
            || source.GetServices<IActionReducer<OrderAggregateState>>().Count() != 3
            || source.GetRequiredService<IStore>().GetState<OrderAggregateState>() != state
            || MapRequest(source, action).Product != "Book")
        {
            throw new InvalidOperationException("Unexpected registration or mapping.");
        }

        List<string> events = [];
        await foreach (var item in effect.HandleAsync(action, state, CancellationToken.None))
        {
            events.Add(item.GetType().Name);
        }

        if (handler.Calls != 1 || events is not [nameof(CreateOrderExecutingAction), nameof(CreateOrderSucceededAction)])
        {
            throw new InvalidOperationException("Unexpected events or request count.");
        }

        Console.WriteLine($"Feature={feature.FeatureKey} registrations=1 mappers=1 effects={effect.EffectCount} reducers=3");
        Console.WriteLine($"Requests={handler.Calls} lifecycle={string.Join(',', events)}");
    }

    private static Features.OrderAggregate.Dtos.CreateOrderRequestDto MapRequest(
        IServiceProvider source,
        CreateOrderAction action
    ) =>
        source.GetServices<IMapper<CreateOrderAction, CreateOrderRequestDto>>().Single().Map(action);
}
