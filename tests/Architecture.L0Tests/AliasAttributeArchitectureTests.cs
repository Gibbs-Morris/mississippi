using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;

using Mississippi.DomainModeling.TestHarness.Architecture;

using MississippiTests.Architecture.L0Tests;


namespace Mississippi.Architecture.L0Tests;

/// <summary>
///     Architecture tests enforcing that framework type aliases match current CLR namespaces.
/// </summary>
/// <remarks>
///     This rule validates type-level Orleans <c>[Alias]</c> values only.
///     It intentionally excludes member-level grain method aliases and generated artifacts.
/// </remarks>
public sealed class AliasAttributeArchitectureTests
{
    private static readonly AliasValidationSummary Summary = AliasAssemblyAudit.Analyze(
        typeof(AliasAttributeArchitectureTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Where(static attribute => attribute.Value == "ArchitectureFrameworkAssembly")
            .Select(static attribute => attribute.Key),
        Directory.EnumerateFiles(AppContext.BaseDirectory, "Mississippi.*.dll"),
        AssemblyLoadContext.Default.LoadFromAssemblyPath,
        AliasValidationExceptionRegistry.Rules);

    /// <summary>
    ///     Verifies that the centralized exception registry is valid for framework assemblies.
    /// </summary>
    [Fact]
    public void AliasExceptionRegistryShouldBeValid()
    {
        Assert.True(Summary.ConfigurationErrors.IsEmpty, Summary.FormatReport());
    }

    /// <summary>
    ///     Verifies that framework aliases match the current fully qualified type names.
    /// </summary>
    [Fact]
    public void FrameworkAliasesShouldMatchCurrentTypeNames()
    {
        Assert.True(Summary.Mismatches.IsEmpty, Summary.FormatReport());
    }
}