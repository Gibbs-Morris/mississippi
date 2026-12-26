using System;
using System.Collections.Generic;

using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;

using Mississippi.DomainModeling.Abstractions;
using Mississippi.Hosting.Client;
using Mississippi.Hosting.Runtime;
using Mississippi.Hosting.Runtime.Abstractions;
using Mississippi.Reservoir.Abstractions;

using ISiloBuilder = Orleans.Hosting.ISiloBuilder;


namespace MississippiTests.Architecture.L0Tests.Registrations;

/// <summary>
///     Lists the supported registration boundaries and one usable call per root.
/// </summary>
/// <remarks>
///     Internal children, generated application helpers and the empty Refraction methods tracked by #1222
///     are outside this contract. The generic serialization provider helper uses a separate Register API.
/// </remarks>
internal static class SupportedRegistrationRoots
{
    /// <summary>Defines the supported calls independently of registration discovery.</summary>
    /// <returns>One call for each public feature boundary.</returns>
    internal static RegistrationRoot[] GetRoots()
    {
        Type services = typeof(IServiceCollection);
        Type runtime = typeof(IRuntimeBuilder);
        Type reservoir = typeof(IReservoirBuilder);
        Type webAssembly = typeof(WebAssemblyHostBuilder);
        Type silo = typeof(ISiloBuilder);
        return
        [
            new("Aqueduct.Gateway", "AqueductRegistrations", "AddAqueduct", services, services, 1),
            new("Brooks.Serialization.Json", "ServiceRegistration", "AddJsonSerialization", services, services),
            new("Common.Abstractions", "Mapping.MappingRegistrations", "AddMapper", services, services, 3),
            new(
                "DomainModeling.Abstractions",
                "SagaStepInfoRegistrations",
                "AddSagaStepInfo",
                services,
                services,
                1,
                typeof(IReadOnlyList<SagaStepInfo>)),
            new("DomainModeling.Runtime", "AggregateRegistrations", "AddAggregateSupport", services, services),
            new("DomainModeling.Runtime", "SagaRegistrations", "AddSagaOrchestration", services, services, 2),
            new("DomainModeling.Runtime", "UxProjectionRegistrations", "AddUxProjections", services, services),
            new("Inlet.Gateway.Abstractions", "InletInProcessRegistrations", "AddInletInProcess", services, services),
            new("Inlet.Gateway", "InletServerRegistrations", "AddInletServer", services, services),
            new("Inlet.Runtime", "InletSiloRegistrations", "AddInletSilo", services, services),
            new("Tributary.Runtime", "ReducerRegistrations", "AddReducer", services, services, 3),
            new("Tributary.Runtime", "SnapshotRegistrations", "AddSnapshotCaching", services, services),
            new("Undercurrent.Domain", "UndercurrentDomainRegistrations", "AddUndercurrentDomain", services, services),

            // Runtime features compose on the staged builder.
            new("Aqueduct.Runtime", "AqueductRuntimeRegistrations", "AddAqueduct", runtime, runtime),
            new("Brooks.Runtime", "BrooksRuntimeRegistrations", "AddEventSourcing", runtime, runtime),
            new(
                "Brooks.Runtime.Storage.Cosmos",
                "BrookStorageProviderRegistrations",
                "AddCosmosBrookStorageProvider",
                runtime,
                runtime),
            new(
                "Tributary.Runtime.Storage.Cosmos",
                "SnapshotStorageProviderRegistrations",
                "AddCosmosSnapshotStorageProvider",
                runtime,
                runtime),

            // Both startup paths return a Reservoir builder. The individual built-ins are also public features.
            new("Reservoir.Core", "ReservoirRegistrations", "AddReservoir", services, reservoir),
            new(
                "Reservoir.Client",
                "ReservoirWebAssemblyHostBuilderRegistrations",
                "AddReservoir",
                webAssembly,
                reservoir),
            new("Reservoir.Client", "ReservoirDevToolsRegistrations", "AddReservoirDevTools", reservoir, reservoir),
            new(
                "Reservoir.Client",
                "BuiltIn.ReservoirBlazorBuiltInRegistrations",
                "AddReservoirBlazorBuiltIns",
                reservoir,
                reservoir),
            new(
                "Reservoir.Client",
                "BuiltIn.Navigation.NavigationFeatureRegistration",
                "AddBuiltInNavigation",
                reservoir,
                reservoir),
            new(
                "Reservoir.Client",
                "BuiltIn.Lifecycle.LifecycleFeatureRegistration",
                "AddBuiltInLifecycle",
                reservoir,
                reservoir),
            new("Inlet.Client", "InletClientRegistrations", "AddInletClient", reservoir, reservoir),
            new("Inlet.Client", "InletBlazorRegistrations", "AddInletBlazorSignalR", reservoir, reservoir),
            new(
                "Inlet.Client",
                "SignalRConnection.SignalRConnectionRegistrations",
                "AddSignalRConnectionFeature",
                reservoir,
                reservoir),

            // Terminal attachment retains the original host builder and takes the matching composition callback.
            new(
                "Hosting.Client",
                "ClientHostingRegistrations",
                "UseMississippi",
                webAssembly,
                webAssembly,
                Argument: typeof(Action<ClientBuilder>)),
            new(
                "Hosting.Runtime",
                "RuntimeHostingRegistrations",
                "UseMississippi",
                silo,
                silo,
                Argument: typeof(Action<RuntimeBuilder>)),
        ];
    }
}