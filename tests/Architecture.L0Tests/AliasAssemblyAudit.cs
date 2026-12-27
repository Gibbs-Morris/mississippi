using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

using Mississippi.DomainModeling.TestHarness.Architecture;


namespace MississippiTests.Architecture.L0Tests;

/// <summary>
///     Requires the complete framework assembly set before applying the shared alias policy.
/// </summary>
internal static class AliasAssemblyAudit
{
    /// <summary>Checks all required assemblies and validates their type aliases.</summary>
    /// <param name="expectedFileNames">Framework filenames recorded from source projects at build time.</param>
    /// <param name="assemblyPaths">Mississippi DLLs discovered in the test output.</param>
    /// <param name="load">Loads an assembly from a discovered path.</param>
    /// <param name="exceptionRules">The documented exceptions to apply during alias validation.</param>
    /// <returns>The shared validator's report for the complete assembly set.</returns>
    internal static AliasValidationSummary Analyze(
        IEnumerable<string> expectedFileNames,
        IEnumerable<string> assemblyPaths,
        Func<string, Assembly> load,
        IEnumerable<AliasValidationExceptionRule> exceptionRules
    )
    {
        HashSet<string> missing = new(expectedFileNames, StringComparer.Ordinal);
        if (missing.Count == 0)
        {
            throw new InvalidOperationException("The framework assembly inventory is empty.");
        }

        List<Assembly> assemblies = [];
        foreach (string path in assemblyPaths.Order(StringComparer.Ordinal))
        {
            string fileName = Path.GetFileName(path);
            if (IsTestAssembly(fileName))
            {
                continue;
            }

            Assembly assembly = LoadCompleteAssembly(path, load);
            string? name = assembly.GetName().Name;
            if (!string.Equals(fileName, $"{name}.dll", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Framework file '{path}' contains assembly '{name}'.");
            }

            missing.Remove(fileName);
            assemblies.Add(assembly);
        }

        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                $"The alias audit is missing {string.Join(", ", missing.Order(StringComparer.Ordinal))}.");
        }

        return AliasValidation.AnalyzeAssemblies(assemblies, exceptionRules);
    }

    private static bool IsTestAssembly(
        string fileName
    ) =>
        fileName.Contains(".Tests.", StringComparison.Ordinal) ||
        fileName.Contains(".L0Tests.", StringComparison.Ordinal) ||
        fileName.Contains(".L1Tests.", StringComparison.Ordinal) ||
        fileName.Contains(".L2Tests.", StringComparison.Ordinal) ||
        fileName.Contains(".L3Tests.", StringComparison.Ordinal) ||
        fileName.Contains(".L4Tests.", StringComparison.Ordinal) ||
        fileName.Contains("Testing.Utilities", StringComparison.Ordinal);

    private static Assembly LoadCompleteAssembly(
        string path,
        Func<string, Assembly> load
    )
    {
        try
        {
            Assembly assembly = load(path);

            // The shared validator accepts partial type loads. This audit requires every type.
            _ = assembly.GetTypes();
            return assembly;
        }
        catch (Exception exception) when (exception is IOException or BadImageFormatException
                                              or UnauthorizedAccessException or TypeLoadException
                                              or ReflectionTypeLoadException)
        {
            throw new InvalidOperationException($"Cannot inspect '{path}'. {exception.Message}", exception);
        }
    }
}