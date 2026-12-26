using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

using Mississippi.Architecture.L0Tests;
using Mississippi.Brooks.Abstractions;
using Mississippi.DomainModeling.TestHarness.Architecture;

using Moq;


namespace MississippiTests.Architecture.L0Tests;

/// <summary>
///     Verifies the assembly and type population passed to the framework alias validator.
/// </summary>
public sealed class AliasAssemblyAuditTests
{
    private const string BrooksFile = "Mississippi.Brooks.Abstractions.dll";

    private const string FixtureFile = "Mississippi.Fixture.dll";

    private static Mock<Assembly> CreateFixtureAssembly()
    {
        Mock<Assembly> assembly = new();
        assembly.SetupGet(candidate => candidate.FullName).Returns("Mississippi.Fixture");
        assembly.Setup(candidate => candidate.GetName()).Returns(new AssemblyName("Mississippi.Fixture"));
        return assembly;
    }

    /// <summary>Verifies that only test filenames are excluded, regardless of their parent directory.</summary>
    [Fact]
    public void AuditChecksEveryFrameworkFileUnderTestNamedParent()
    {
        const string harnessFile = "Mississippi.DomainModeling.TestHarness.dll";
        string brooks = Path.Join("run.L0Tests.1", BrooksFile);
        string harness = Path.Join("run.L0Tests.1", harnessFile);
        List<string> loaded = [];
        AliasValidationSummary summary = AliasAssemblyAudit.Analyze(
            [BrooksFile, harnessFile],
            [
                harness,
                "Mississippi.Sample.Tests.dll",
                "Mississippi.Sample.L0Tests.dll",
                "Mississippi.Sample.L1Tests.dll",
                "Mississippi.Sample.L2Tests.dll",
                "Mississippi.Sample.L3Tests.dll",
                "Mississippi.Sample.L4Tests.dll",
                "Mississippi.Testing.Utilities.dll",
                brooks,
            ],
            path =>
            {
                loaded.Add(path);
                return path == brooks ? typeof(BrookKey).Assembly : typeof(AliasValidation).Assembly;
            },
            []);
        Assert.Equal([brooks, harness], loaded);
        Assert.Empty(summary.ConfigurationErrors);
        Assert.Empty(summary.Mismatches);
    }

    /// <summary>Verifies a missing file cannot be hidden by a successful load.</summary>
    [Fact]
    public void AuditNamesMissingFrameworkFile()
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            AliasAssemblyAudit.Analyze([BrooksFile, FixtureFile], [BrooksFile], _ => typeof(BrookKey).Assembly, []));
        Assert.Contains(FixtureFile, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(BrooksFile, error.Message, StringComparison.Ordinal);
    }

    /// <summary>Verifies that a loader failure identifies the file as well as the cause.</summary>
    [Fact]
    public void AuditNamesUnloadableFrameworkFile()
    {
        BadImageFormatException failure = new("Invalid fixture image.");
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            AliasAssemblyAudit.Analyze([FixtureFile], [FixtureFile], _ => throw failure, []));
        Assert.Contains(FixtureFile, error.Message, StringComparison.Ordinal);
        Assert.Contains(failure.Message, error.Message, StringComparison.Ordinal);
        Assert.Same(failure, error.InnerException);
    }

    /// <summary>Verifies that a different assembly cannot satisfy a required filename.</summary>
    [Fact]
    public void AuditRejectsDifferentAssemblyInExpectedFile()
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            AliasAssemblyAudit.Analyze([FixtureFile], [FixtureFile], _ => typeof(BrookKey).Assembly, []));
        Assert.Contains(FixtureFile, error.Message, StringComparison.Ordinal);
        Assert.Contains("Mississippi.Brooks.Abstractions", error.Message, StringComparison.Ordinal);
    }

    /// <summary>Verifies the audit requires an independent inventory even when files are present.</summary>
    [Fact]
    public void AuditRejectsEmptyInventory()
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            AliasAssemblyAudit.Analyze([], [BrooksFile], _ => typeof(BrookKey).Assembly, []));
        Assert.Contains("inventory is empty", error.Message, StringComparison.Ordinal);
    }

    /// <summary>Verifies partially loaded types cannot silently escape validation.</summary>
    [Fact]
    public void AuditRejectsPartialTypeLoads()
    {
        ReflectionTypeLoadException failure = new(
            [typeof(NamespaceMismatchFixture), null],
            [new TypeLoadException("Fixture type could not be loaded.")]);
        Mock<Assembly> assembly = CreateFixtureAssembly();
        assembly.Setup(candidate => candidate.GetTypes()).Throws(failure);
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            AliasAssemblyAudit.Analyze([FixtureFile], [FixtureFile], _ => assembly.Object, []));
        Assert.Contains(FixtureFile, error.Message, StringComparison.Ordinal);
        Assert.Same(failure, error.InnerException);
    }

    /// <summary>Verifies that test files alone cannot satisfy the required inventory.</summary>
    [Fact]
    public void AuditRejectsTestOnlyInput()
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => AliasAssemblyAudit.Analyze(
            [BrooksFile],
            ["Mississippi.Sample.L0Tests.dll"],
            _ => throw new InvalidOperationException("A test assembly reached the loader."),
            []));
        Assert.Contains(BrooksFile, error.Message, StringComparison.Ordinal);
    }

    /// <summary>Verifies an intentional identity exception leaves unrelated mismatches visible.</summary>
    [Fact]
    public void AuditRespectsOnlyJustifiedExceptions()
    {
        Mock<Assembly> assembly = CreateFixtureAssembly();
        assembly.Setup(candidate => candidate.GetTypes())
            .Returns([typeof(NamespaceMismatchFixture), typeof(GenericAliasFixture<>)]);
        AliasValidationExceptionRule rule = new(
            typeof(NamespaceMismatchFixture).FullName,
            null,
            AliasExceptionClassification.IntentionalPreservedIdentity,
            "Preserve this fixture's earlier identity.");
        AliasValidationSummary original = AliasAssemblyAudit.Analyze(
            [FixtureFile],
            [FixtureFile],
            _ => assembly.Object,
            []);
        Assert.Contains(original.Mismatches, mismatch => mismatch.TypeFullName == rule.TypeFullName);
        AliasValidationSummary summary = AliasAssemblyAudit.Analyze(
            [FixtureFile],
            [FixtureFile],
            _ => assembly.Object,
            [rule]);
        Assert.Empty(summary.ConfigurationErrors);
        Assert.Equal(rule, Assert.Single(summary.ActiveExceptions));
        AliasValidationResult other = Assert.Single(summary.Mismatches);
        Assert.Equal(typeof(GenericAliasFixture<>).FullName, other.TypeFullName);
        Assert.Equal("Wrong.GenericAliasFixture", other.ActualAlias);
    }
}