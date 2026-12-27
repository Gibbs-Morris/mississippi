using System.IO;


namespace MississippiTests.Sdk.Client.L0Tests;

/// <summary>
///     Exercise the package checks without reading archives or invoking a compiler.
/// </summary>
public sealed class ClientPackageInspectorTests
{
    private const string Core = "Mississippi.Inlet.Generators.Core.dll";

    private const string Generator = "Mississippi.Inlet.Client.Generators.dll";

    private const string Library = "lib/net11.0/Mississippi.Sdk.Client.dll";

    private const string PackagedCore = "analyzers/dotnet/cs/" + Core;

    private const string PackagedGenerator = "analyzers/dotnet/cs/" + Generator;

    private static readonly string SdkAnalyzers = Path.Join("sdk", "analyzers", "dotnet", "cs");

    private static readonly string SdkCore = Path.Join(SdkAnalyzers, Core);

    private static readonly string SdkGenerator = Path.Join(SdkAnalyzers, Generator);

    /// <summary>
    ///     Accept the SDK library and its two compiler assets in any archive order.
    /// </summary>
    [Fact]
    public void ArchiveAllowsDocumentationAlongsideTheRequiredAssemblies() =>
        ClientPackageInspector.VerifyArchive([Library, PackagedCore, "README.md", PackagedGenerator]);

    /// <summary>
    ///     Reject missing or misplaced assemblies even when another compiler asset is present.
    /// </summary>
    /// <param name="entry">The entry replacing the generator.</param>
    [Theory]
    [InlineData("README.md")]
    [InlineData("lib/netstandard2.0/" + Generator)]
    [InlineData("analyzers/dotnet/cs/Mississippi.Inlet.Gateway.Generators.dll")]
    public void ArchiveRejectsAnInvalidGenerator(
        string entry
    ) =>
        Assert.Throws<InvalidDataException>(() => ClientPackageInspector.VerifyArchive([Library, PackagedCore, entry]));

    /// <summary>
    ///     Reject duplicates, unrelated roles and copies of compiler dependencies in runtime assets.
    /// </summary>
    /// <param name="entry">The unexpected assembly.</param>
    [Theory]
    [InlineData(PackagedGenerator)]
    [InlineData("analyzers/dotnet/cs/Mississippi.Inlet.Runtime.Generators.dll")]
    [InlineData("lib/net11.0/" + Core)]
    [InlineData("analyzers/dotnet/cs/Microsoft.CodeAnalysis.dll")]
    [InlineData("lib/net11.0/Microsoft.CodeAnalysis.dll")]
    [InlineData("lib/net11.0/Microsoft.CodeAnalysis.CSharp.dll")]
    public void ArchiveRejectsExtraAssemblies(
        string entry
    ) =>
        Assert.Throws<InvalidDataException>(() =>
            ClientPackageInspector.VerifyArchive([Library, PackagedCore, PackagedGenerator, entry]));

    /// <summary>
    ///     Ignore other SDK analyzers and allow only the client generator to be removed in the control.
    /// </summary>
    [Fact]
    public void CompilerCheckDistinguishesTheControlFromTheInstalledSdk()
    {
        ClientPackageInspector.VerifyCompilerInputs(
            [SdkCore, "Orleans.CodeGenerator.dll", SdkGenerator],
            SdkAnalyzers,
            true);
        ClientPackageInspector.VerifyCompilerInputs([SdkCore], SdkAnalyzers, false);
        Assert.Throws<InvalidDataException>(() => ClientPackageInspector.VerifyCompilerInputs([], SdkAnalyzers, false));
        Assert.Throws<InvalidDataException>(() =>
            ClientPackageInspector.VerifyCompilerInputs([SdkCore], SdkAnalyzers, true));
        Assert.Throws<InvalidDataException>(() =>
            ClientPackageInspector.VerifyCompilerInputs([SdkGenerator], SdkAnalyzers, true));
        Assert.Throws<InvalidDataException>(() =>
            ClientPackageInspector.VerifyCompilerInputs([SdkCore, SdkGenerator], SdkAnalyzers, false));
        Assert.Throws<InvalidDataException>(() =>
            ClientPackageInspector.VerifyCompilerInputs([SdkCore, SdkGenerator, SdkGenerator], SdkAnalyzers, true));
    }

    /// <summary>
    ///     Reject same-named analyzers supplied by another package or build import.
    /// </summary>
    [Fact]
    public void CompilerCheckRequiresTheSdkCopiesInBothBuilds()
    {
        string otherCore = Path.Join("other", Core);
        string otherGenerator = Path.Join("other", Generator);
        Assert.Throws<InvalidDataException>(() =>
            ClientPackageInspector.VerifyCompilerInputs([SdkCore, otherGenerator], SdkAnalyzers, true));
        Assert.Throws<InvalidDataException>(() =>
            ClientPackageInspector.VerifyCompilerInputs([otherCore, SdkGenerator], SdkAnalyzers, true));
        Assert.Throws<InvalidDataException>(() =>
            ClientPackageInspector.VerifyCompilerInputs([otherCore], SdkAnalyzers, false));
    }
}