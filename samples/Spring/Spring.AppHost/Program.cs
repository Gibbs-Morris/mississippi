using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Azure;
using Aspire.Hosting.Dotnet;
using Aspire.Hosting.Orleans;

using Microsoft.Extensions.Configuration;


IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder(args);
bool springAuthProofModeEnabled = builder.Configuration.GetValue("Spring:AuthProofMode", false);

// Add Azure Storage (Azurite emulator)
IResourceBuilder<AzureStorageResource> storage = builder.AddAzureStorage("storage").RunAsEmulator();

// Add Azure Blob Storage for distributed locking (Brooks)
IResourceBuilder<AzureBlobStorageResource> blobs = storage.AddBlobs("blobs");

// Add Azure Table Storage for Orleans clustering
IResourceBuilder<AzureTableStorageResource> clusteringTable = storage.AddTables("clustering");

// Add Azure Table Storage for Orleans reminders
IResourceBuilder<AzureTableStorageResource> reminderTable = storage.AddTables("reminders");

// Add Azure Blob Storage for Orleans grain state
IResourceBuilder<AzureBlobStorageResource> grainState = storage.AddBlobs("grainstate");

// Add Cosmos DB using the Linux vNext emulator for event sourcing storage (Brooks + Snapshots)
IResourceBuilder<AzureCosmosDBResource> cosmos = builder.AddAzureCosmosDB("cosmos")
    .RunAsEmulator(emulator =>
    {
        emulator.WithDataExplorer();
#pragma warning disable ASPIRECERTIFICATES001
        emulator.WithoutHttpsCertificate();
#pragma warning restore ASPIRECERTIFICATES001
    });
_ = cosmos.AddCosmosDatabase("spring-db");

// Configure Orleans with Azure Storage for clustering, grain state, and in-memory streaming
OrleansService orleans = builder.AddOrleans("default")
    .WithClustering(clusteringTable)
    .WithReminders(reminderTable)
    .WithGrainStorage("Default", grainState)
    .WithMemoryGrainStorage("PubSubStore")
    .WithMemoryStreaming("StreamProvider");

// Add MississippiSamples.Spring.Runtime - business runtime host (runs in an Orleans silo)
// WithReference cosmos/blobs for event sourcing storage (Brooks + Snapshots)
// WithHealthCheck ensures the runtime host is fully ready before dependents start
IResourceBuilder<DotnetProjectResource> springRuntime = builder
    .AddDotnetProject("spring-runtime", "../Spring.Runtime/Spring.Runtime.csproj")
    .WithReference(orleans)
    .WithReference(cosmos)
    .WithReference(blobs)
    .WaitFor(storage)
    .WaitFor(cosmos)
    .WithHttpHealthCheck("/health");

// Add MississippiSamples.Spring.Gateway with resource references
// This host is an Orleans client that connects to the runtime host's Orleans silo
// WaitFor ensures the gateway doesn't start until dependencies are ready
IResourceBuilder<DotnetProjectResource> springGateway = builder
    .AddDotnetProject("spring-gateway", "../Spring.Gateway/Spring.Gateway.csproj")
    .WithReference(orleans.AsClient())
    .WaitFor(storage)
    .WaitFor(springRuntime)
    .WithHttpHealthCheck("/health", endpointName: "http")
    .WithExternalHttpEndpoints();
if (springAuthProofModeEnabled)
{
    springGateway.WithEnvironment("SpringAuth__Enabled", "true");
    springGateway.WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development");
    springGateway.WithEnvironment("DOTNET_ENVIRONMENT", "Development");
}

await builder.Build().RunAsync();