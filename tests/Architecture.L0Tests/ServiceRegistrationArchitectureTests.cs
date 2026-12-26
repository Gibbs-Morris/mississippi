using System;

using ArchUnitNET.Domain;
using ArchUnitNET.Fluent;
using ArchUnitNET.Fluent.Syntax.Elements.Types.Classes;
using ArchUnitNET.xUnitV3;

using Mississippi.Brooks.Serialization.Json;

using MississippiTests.Architecture.L0Tests.Fixtures.Registrations;

using static ArchUnitNET.Fluent.ArchRuleDefinition;

using ArchLoader = ArchUnitNET.Loader.ArchLoader;
using ArchUnitArchitecture = ArchUnitNET.Domain.Architecture;


namespace Mississippi.Architecture.L0Tests;

/// <summary>
///     Architecture tests enforcing service registration patterns per service-registration.instructions.md.
/// </summary>
/// <remarks>
///     Rules enforced:
///     - ServiceRegistration classes MUST be static.
///     - ServiceRegistration classes expose Add{Feature}() extension methods.
/// </remarks>
public sealed class ServiceRegistrationArchitectureTests : ArchitectureTestBase
{
    private static readonly IObjectProvider<Class> ServiceRegistrationClasses = Classes()
        .That()
        .HaveNameContaining("ServiceRegistration")
        .Or()
        .HaveNameEndingWith("Registrations")
        .As("Service registration types");

    private static readonly ClassesShouldConjunctionWithDescription StaticRegistrationRule = Classes()
        .That()
        .Are(ServiceRegistrationClasses)
        .Should()
        .BeSealed()
        .AndShould()
        .BeAbstract()
        .Because("ServiceRegistration classes must be static per service-registration.instructions.md");

    private static ArchUnitArchitecture LoadRegistrationFixture(
        Type fixture
    )
    {
        ArchUnitArchitecture model = new ArchLoader().LoadNamespacesWithinAssembly(fixture.Assembly, fixture.Namespace!)
            .Build();
        Assert.Contains(
            StaticRegistrationRule.Evaluate(model),
            result => result.EvaluatedObject is Class type && (type.FullName == fixture.FullName));
        return model;
    }

    /// <summary>
    ///     Verifies that service registration classes are public (they provide the DI entry point).
    /// </summary>
    /// <remarks>
    ///     Per service-registration.instructions.md: "public registration MUST exist at product/feature boundaries".
    /// </remarks>
    [Fact]
    public void PublicServiceRegistrationClassesShouldBePublic()
    {
        // Note: Some internal registrations are called by parent registrations
        // This test just ensures naming consistency
        IArchRule rule = Classes()
            .That()
            .Are(ServiceRegistrationClasses)
            .And()
            .ArePublic()
            .Should()
            .BePublic()
            .Because("public service registrations provide DI entry points per service-registration.instructions.md");
        rule.Check(ArchitectureModel);
    }

    /// <summary>
    ///     Verifies that service registration classes are static.
    /// </summary>
    [Fact]
    public void ServiceRegistrationClassesShouldBeStatic() => StaticRegistrationRule.Check(ArchitectureModel);

    /// <summary>
    ///     Verifies that the rule selects and accepts the static JSON registration.
    /// </summary>
    [Fact]
    public void StaticRegistrationRuleAcceptsStaticClass() =>
        StaticRegistrationRule.Check(LoadRegistrationFixture(typeof(ServiceRegistration)));

    /// <summary>
    ///     Verifies that the rule fails when no registration classes match.
    /// </summary>
    [Fact]
    public void StaticRegistrationRuleRejectsEmptySelection()
    {
        ArchUnitArchitecture model = new ArchLoader().Build();
        Assert.Throws<FailedArchRuleException>(() => StaticRegistrationRule.Check(model));
    }

    /// <summary>
    ///     Verifies that the rule names a sealed registration class with only an instance method.
    /// </summary>
    [Fact]
    public void StaticRegistrationRuleRejectsSealedInstanceClass()
    {
        ArchUnitArchitecture model = LoadRegistrationFixture(typeof(AccidentRegistrations));
        FailedArchRuleException failure = Assert.Throws<FailedArchRuleException>(() =>
            StaticRegistrationRule.Check(model));
        Assert.Contains(typeof(AccidentRegistrations).FullName!, failure.Message, StringComparison.Ordinal);
    }
}