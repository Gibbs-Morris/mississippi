using System;
using System.IO;
using System.Reflection;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.Extensions.DependencyInjection;


namespace MississippiTests.Architecture.L0Tests.Registrations;

/// <summary>
///     Verifies the registration rule with an isolated assembly that contains both valid and invalid entry points.
/// </summary>
public sealed class RegistrationRootTests
{
    private static readonly RegistrationRoot ValidRoot = new(
        "RegistrationFixtures",
        "Supported.ValidRegistrations",
        "AddFeature",
        typeof(IServiceCollection),
        typeof(IServiceCollection));

    private static readonly RegistrationRoot TerminalRoot = ValidRoot with
    {
        Operation = "UseMississippi",
        Argument = typeof(Action<string>),
    };

    private static readonly CSharpCompilation FixtureCompilation = CreateFixtureCompilation();

    private static readonly Assembly Fixtures = CompileFixtures();

    private static EmitResult CompileClient(
        string feature,
        string call
    )
    {
        string source = $$"""
                          using Microsoft.Extensions.DependencyInjection;
                          using Mississippi.RegistrationFixtures.{{feature}};

                          public static class Startup
                          {
                              public static IServiceCollection Configure(IServiceCollection services) => {{call}};
                          }
                          """;
        CSharpCompilation client = CSharpCompilation.Create(
            "RegistrationClient",
            [CSharpSyntaxTree.ParseText(source, cancellationToken: TestContext.Current.CancellationToken)],
            [.. FixtureCompilation.References, FixtureCompilation.ToMetadataReference()],
            new(OutputKind.DynamicallyLinkedLibrary));
        return client.Emit(Stream.Null, cancellationToken: TestContext.Current.CancellationToken);
    }

    private static Assembly CompileFixtures()
    {
        using MemoryStream stream = new();
        EmitResult result = FixtureCompilation.Emit(stream, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return Assembly.Load(stream.ToArray());
    }

    private static CSharpCompilation CreateFixtureCompilation()
    {
        const string Supported = """
                                 using System;
                                 using Microsoft.Extensions.DependencyInjection;

                                 namespace Mississippi.RegistrationFixtures.Supported;

                                 public static class ValidRegistrations
                                 {
                                     public static IServiceCollection AddFeature(this IServiceCollection services) => services;
                                     public static IServiceCollection AddFeature(this IServiceCollection services, int value = 0) => services;
                                     public static IServiceCollection AddFeature(this IServiceCollection services, string value = "") => services;
                                     public static IServiceCollection UseMississippi(this IServiceCollection services, Action<string> configure, bool option = false) => services;
                                 }

                                 internal static class ChildRegistrations { }
                                 """;
        const string Ambiguous = """
                                 using Microsoft.Extensions.DependencyInjection;

                                 namespace Mississippi.RegistrationFixtures.Ambiguous;

                                 public static class FeatureRegistrations
                                 {
                                     public static IServiceCollection AddFeature(this IServiceCollection services, int value = 0) => services;
                                     public static IServiceCollection AddFeature(this IServiceCollection services, string value = "") => services;
                                 }
                                 """;
        const string Source = """
                              using System;
                              using Microsoft.Extensions.DependencyInjection;

                              namespace Mississippi.RegistrationFixtures;

                              internal static class HiddenRegistrations
                              {
                                  public static IServiceCollection AddFeature(this IServiceCollection services) => services;
                              }

                              public static class RenamedExtensions
                              {
                                  public static IServiceCollection AddFeature(this IServiceCollection services) => services;
                              }

                              public static class MissingMethodRegistrations { }

                              public static class OtherMethodRegistrations
                              {
                                  public static IServiceCollection AddOther(this IServiceCollection services) => services;
                              }

                              public static class HiddenMethodRegistrations
                              {
                                  internal static IServiceCollection AddFeature(this IServiceCollection services) => services;
                              }

                              public static class NonExtensionRegistrations
                              {
                                  public static IServiceCollection AddFeature(IServiceCollection services) => services;
                              }

                              public static class WrongReceiverRegistrations
                              {
                                  public static IServiceCollection AddFeature(this object services) => (IServiceCollection)services;
                              }

                              public static class WrongResultRegistrations
                              {
                                  public static object AddFeature(this IServiceCollection services) => services;
                                  public static IServiceCollection AddFeature(this IServiceCollection services, int value = 0) => services;
                              }

                              public static class GenericRegistrations
                              {
                                  public static IServiceCollection AddFeature<T>(this IServiceCollection services) => services;
                              }

                              public static class RequiredArgumentRegistrations
                              {
                                  public static IServiceCollection AddFeature(this IServiceCollection services, int value) => services;
                              }

                              public static class RequiredCallbackTailRegistrations
                              {
                                  public static IServiceCollection UseMississippi(this IServiceCollection services, Action<string> configure, bool option) => services;
                              }

                              public static class WrongCallbackRegistrations
                              {
                                  public static IServiceCollection UseMississippi(this IServiceCollection services, Action<object> configure) => services;
                              }
                              """;
        return CSharpCompilation.Create(
            "Mississippi.RegistrationFixtures",
            [
                CSharpSyntaxTree.ParseText(Ambiguous, cancellationToken: TestContext.Current.CancellationToken),
                CSharpSyntaxTree.ParseText(Supported, cancellationToken: TestContext.Current.CancellationToken),
                CSharpSyntaxTree.ParseText(Source, cancellationToken: TestContext.Current.CancellationToken),
            ],
            [
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(IServiceCollection).Assembly.Location),
                MetadataReference.CreateFromFile(Assembly.Load("System.Runtime").Location),
            ],
            new(OutputKind.DynamicallyLinkedLibrary));
    }

    /// <summary>Verifies that callers can omit optional parameters after the callback.</summary>
    [Fact]
    public void AcceptsOptionalParameterAfterCallback() =>
        Assert.Empty(RegistrationRoot.FindViolations([Fixtures], [TerminalRoot]));

    /// <summary>Verifies a public root can coexist with a nonpublic child.</summary>
    [Fact]
    public void AcceptsPublicRootAndInternalChild()
    {
        Assert.NotNull(Fixtures.GetType("Mississippi.RegistrationFixtures.Supported.ChildRegistrations"));
        Assert.Empty(RegistrationRoot.FindViolations([Fixtures], [ValidRoot]));
    }

    /// <summary>Verifies that a separate client assembly can call the public extensions.</summary>
    [Fact]
    public void ClientCanCallPublicRoot()
    {
        EmitResult result = CompileClient("Supported", "services.AddFeature().UseMississippi(_ => { })");
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
    }

    /// <summary>Verifies that two optional overloads cannot support an unambiguous call.</summary>
    [Fact]
    public void RejectsAmbiguousOptionalOverloads()
    {
        EmitResult result = CompileClient("Ambiguous", "services.AddFeature()");
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == "CS0121");
        RegistrationRoot expected = ValidRoot with
        {
            ClassName = "Ambiguous.FeatureRegistrations",
        };
        string failure = Assert.Single(RegistrationRoot.FindViolations([Fixtures], [ValidRoot, expected]));
        Assert.Contains("Ambiguous.FeatureRegistrations.AddFeature", failure, StringComparison.Ordinal);
        Assert.Contains("ambiguous", failure, StringComparison.Ordinal);
    }

    /// <summary>Verifies that neither an empty contract nor a missing assembly can pass.</summary>
    [Fact]
    public void RejectsEmptyInputs()
    {
        Assert.Contains(
            "No public registration roots",
            Assert.Single(RegistrationRoot.FindViolations([Fixtures], [])),
            StringComparison.Ordinal);
        Assert.Contains(
            "Mississippi.RegistrationFixtures.Supported.ValidRegistrations.AddFeature",
            Assert.Single(RegistrationRoot.FindViolations([], [ValidRoot])),
            StringComparison.Ordinal);
    }

    /// <summary>Verifies that the expected callback alone must be sufficient to attach the host.</summary>
    /// <param name="className">The registration class with an incompatible signature.</param>
    [Theory]
    [InlineData("WrongCallbackRegistrations")]
    [InlineData("RequiredCallbackTailRegistrations")]
    public void RejectsIncompatibleTerminalCall(
        string className
    )
    {
        RegistrationRoot expected = TerminalRoot with
        {
            ClassName = className,
        };
        string failure = Assert.Single(RegistrationRoot.FindViolations([Fixtures], [ValidRoot, expected]));
        Assert.Contains($"{className}.UseMississippi", failure, StringComparison.Ordinal);
        Assert.Contains("System.String", failure, StringComparison.Ordinal);
    }

    /// <summary>Verifies that a valid neighbor cannot hide a missing or unusable root.</summary>
    /// <param name="className">The expected class name.</param>
    /// <param name="reason">The expected cause of failure.</param>
    [Theory]
    [InlineData("HiddenRegistrations", "public static class")]
    [InlineData("MissingRegistrations", "Could not find the registration class")]
    [InlineData("MissingMethodRegistrations", "public static extension method")]
    [InlineData("OtherMethodRegistrations", "public static extension method")]
    [InlineData("HiddenMethodRegistrations", "public static extension method")]
    [InlineData("NonExtensionRegistrations", "public static extension method")]
    [InlineData("WrongReceiverRegistrations", "public static extension method")]
    [InlineData("WrongResultRegistrations", "public static extension method")]
    [InlineData("GenericRegistrations", "public static extension method")]
    [InlineData("RequiredArgumentRegistrations", "public static extension method")]
    public void RejectsInvalidRoot(
        string className,
        string reason
    )
    {
        RegistrationRoot expected = ValidRoot with
        {
            ClassName = className,
        };
        string failure = Assert.Single(RegistrationRoot.FindViolations([Fixtures], [ValidRoot, expected]));
        Assert.Contains(
            $"Mississippi.RegistrationFixtures.{className}.AddFeature(this IServiceCollection) -> IServiceCollection",
            failure,
            StringComparison.Ordinal);
        Assert.Contains(reason, failure, StringComparison.Ordinal);
    }

    /// <summary>Verifies that moving the same extension to a wrongly named class breaks the contract.</summary>
    [Fact]
    public void RejectsRenamedRegistrationClass()
    {
        RegistrationRoot renamed = ValidRoot with
        {
            ClassName = "RenamedExtensions",
        };
        Assert.Empty(RegistrationRoot.FindViolations([Fixtures], [renamed]));
        RegistrationRoot expected = renamed with
        {
            ClassName = "RenamedRegistrations",
        };
        string failure = Assert.Single(RegistrationRoot.FindViolations([Fixtures], [ValidRoot, expected]));
        Assert.Contains("RenamedRegistrations.AddFeature", failure, StringComparison.Ordinal);
    }
}