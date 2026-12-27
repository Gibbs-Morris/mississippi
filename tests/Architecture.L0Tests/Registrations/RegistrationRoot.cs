using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;


namespace MississippiTests.Architecture.L0Tests.Registrations;

/// <summary>
///     Describes a supported public call independently of the types found in a framework assembly.
/// </summary>
/// <param name="Package">The package name after the Mississippi prefix.</param>
/// <param name="ClassName">The registration class relative to the package namespace.</param>
/// <param name="Operation">The exact extension method name.</param>
/// <param name="Receiver">The first parameter of the extension method.</param>
/// <param name="Result">The type returned for chaining.</param>
/// <param name="Arity">The number of generic method parameters.</param>
/// <param name="Argument">The additional argument required by the call, if any.</param>
internal sealed record RegistrationRoot(
    string Package,
    string ClassName,
    string Operation,
    Type Receiver,
    Type Result,
    int Arity = 0,
    Type? Argument = null
)
{
    private int SuppliedParameterCount => Argument is null ? 1 : 2;

    /// <summary>Checks every required entry point against the supplied assemblies.</summary>
    /// <param name="assemblies">The assemblies to inspect, including nonpublic types.</param>
    /// <param name="roots">The required registration calls.</param>
    /// <returns>Diagnostics for missing or inaccessible entry points and empty expectations.</returns>
    internal static string[] FindViolations(
        IReadOnlyCollection<Assembly> assemblies,
        IReadOnlyCollection<RegistrationRoot> roots
    )
    {
        if (roots.Count == 0)
        {
            return ["No public registration roots were specified."];
        }

        return roots.Select(root => root.FindViolation(assemblies)).OfType<string>().ToArray();
    }

    private bool CanAcceptCall(
        MethodInfo method
    )
    {
        if ((method.Name != Operation) ||
            (method.GetGenericArguments().Length != Arity) ||
            !method.IsDefined(typeof(ExtensionAttribute), false))
        {
            return false;
        }

        ParameterInfo[] parameters = method.GetParameters();
        if ((parameters.Length < SuppliedParameterCount) ||
            (parameters[0].ParameterType != Receiver) ||
            (Argument is not null && (parameters[1].ParameterType != Argument)))
        {
            return false;
        }

        return parameters.Skip(SuppliedParameterCount).All(parameter => parameter.IsOptional);
    }

    private string? FindViolation(
        IReadOnlyCollection<Assembly> assemblies
    )
    {
        string assemblyName = $"Mississippi.{Package}";
        string fullName = $"{assemblyName}.{ClassName}";
        string argument = Argument is null ? string.Empty : $", {Argument}";
        string arity = Arity == 0 ? string.Empty : $" (generic arity {Arity})";
        string call = $"{fullName}.{Operation}(this {Receiver.Name}{argument}) -> {Result.Name}{arity}";
        Assembly? assembly = assemblies.SingleOrDefault(candidate => candidate.GetName().Name == assemblyName);
        if (assembly is null)
        {
            return $"{call} requires assembly {assemblyName} to be loaded.";
        }

        Type? root = assembly.GetType(fullName);
        if (root is null)
        {
            return $"Could not find the registration class for {call}.";
        }

        if (!root.IsPublic || !root.IsClass || !root.IsSealed || !root.IsAbstract)
        {
            return $"{call} requires a public static class.";
        }

        const BindingFlags Flags = BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly;

        // With identical supplied parameter types, an exact overload beats those needing defaults.
        // Check the return type only after selecting the overload.
        MethodInfo[] applicable = root.GetMethods(Flags).Where(CanAcceptCall).ToArray();
        MethodInfo[] exact = applicable.Where(method => method.GetParameters().Length == SuppliedParameterCount)
            .ToArray();
        MethodInfo[] candidates = exact.Length == 0 ? applicable : exact;
        if (candidates.Length > 1)
        {
            return $"{call} is ambiguous between public static extension methods.";
        }

        return (candidates.Length == 1) && (candidates[0].ReturnType == Result)
            ? null
            : $"{call} requires a matching public static extension method.";
    }
}