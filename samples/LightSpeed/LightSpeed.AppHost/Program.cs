using Aspire.Hosting;


IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder(args);
builder.AddDotnetProject("lightspeed-gateway", "../LightSpeed.Gateway/LightSpeed.Gateway.csproj")
    .WithExternalHttpEndpoints();
await builder.Build().RunAsync();