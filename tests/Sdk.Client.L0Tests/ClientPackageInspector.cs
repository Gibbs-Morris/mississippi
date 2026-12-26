using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;


namespace MississippiTests.Sdk.Client.L0Tests;

/// <summary>
///     Check client SDK assets. The external consumer compiles this same file to check the installed package.
/// </summary>
internal static class ClientPackageInspector
{
    private const string AnalyzerPath = "analyzers/dotnet/cs/";

    private const string Core = "Mississippi.Inlet.Generators.Core.dll";

    private const string Generator = "Mississippi.Inlet.Client.Generators.dll";

    /// <summary>
    ///     Require the two compiler assemblies and the SDK library in their respective package folders.
    /// </summary>
    /// <param name="entries">Full entry names from the client SDK archive.</param>
    public static void VerifyArchive(
        IEnumerable<string> entries
    )
    {
        ArgumentNullException.ThrowIfNull(entries);
        RequireExactly(
            entries.Where(name => name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)),
            AnalyzerPath + Generator,
            AnalyzerPath + Core,
            "lib/net11.0/Mississippi.Sdk.Client.dll");
    }

    /// <summary>
    ///     Check the Mississippi analyzer list passed to the compiler, including the missing-generator control.
    /// </summary>
    /// <param name="fileNames">File names of the resolved analyzers.</param>
    /// <param name="expectGenerator">Whether the client generator should run.</param>
    public static void VerifyCompilerInputs(
        IEnumerable<string> fileNames,
        bool expectGenerator
    )
    {
        ArgumentNullException.ThrowIfNull(fileNames);
        RequireExactly(
            fileNames.Where(name => name.StartsWith("Mississippi.", StringComparison.OrdinalIgnoreCase)),
            expectGenerator ? [Generator, Core] : [Core]);
    }

    private static void RequireExactly(
        IEnumerable<string> actual,
        params string[] expected
    )
    {
        string[] files = actual.Order(StringComparer.Ordinal).ToArray();
        if (!files.SequenceEqual(expected.Order(StringComparer.Ordinal), StringComparer.Ordinal))
        {
            throw new InvalidDataException(
                $"Expected [{string.Join(", ", expected)}], found [{string.Join(", ", files)}].");
        }
    }
}