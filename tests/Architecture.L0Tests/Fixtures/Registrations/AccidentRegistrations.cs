using Microsoft.Extensions.DependencyInjection;


namespace MississippiTests.Architecture.L0Tests.Fixtures.Registrations;

/// <summary>
///     Models a registration class that accidentally requires an instance.
/// </summary>
internal sealed class AccidentRegistrations
{
    /// <summary>Registers this instance with the service collection.</summary>
    /// <param name="services">The services to configure.</param>
    /// <returns>The service collection for chaining.</returns>
    public IServiceCollection AddAccident(
        IServiceCollection services
    ) =>
        services.AddSingleton(this);
}